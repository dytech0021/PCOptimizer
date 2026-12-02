using System;
using System.Windows.Threading;

namespace PCOptimizer.Services
{
    /// <summary>
    /// Detector de "jogo na frente", inclusive em janela SEM BORDA — o modo mais
    /// comum hoje. O detector antigo (GameAwarenessService) só reconhece tela
    /// cheia exclusiva: com o Dota 2 sem borda ele dava 0 detecções, e o app
    /// nunca saía da frente do jogo.
    ///
    /// Serve SÓ para o próprio app sair da frente (pausar a barra transparente e
    /// o vigia do acesso remoto, esconder a janela de brilho). NÃO liga o Turbo
    /// nem a Reserva — esses continuam no sinal antigo, de propósito.
    ///
    /// Custo por verificação (a cada 4 s): ~10 chamadas user32/dwm e, só quando
    /// a janela da frente muda, a leitura do nome do processo. Não varre
    /// processos nem janelas.
    /// </summary>
    public static class ForegroundGameService
    {
        private static DispatcherTimer? _poll;
        private static int _misses;
        private static IntPtr _cachedHwnd;
        private static int _cachedPid;
        private static string _cachedName = "";

        public static bool IsActive { get; private set; }
        public static string? GameName { get; private set; }

        /// <summary>Disparado quando um jogo entra ou sai da frente.</summary>
        public static event Action<bool>? Changed;

        /// <summary>Disparado a cada verificação, com a leitura crua (há jogo na frente agora?).</summary>
        public static event Action<bool>? Polled;

        public static void Start()
        {
            if (_poll != null) return;
            _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
            _poll.Tick += (_, _) => Check();
            _poll.Start();
        }

        public static void Stop()
        {
            _poll?.Stop();
            _poll = null;
        }

        private static void Check()
        {
            bool reading;
            string name = "";
            try { reading = ForegroundLooksLikeGame(out _, out name); }
            catch (Exception ex) { Logger.Error(ex, "ForegroundGame.Check"); reading = false; }

            try { Polled?.Invoke(reading); }
            catch (Exception ex) { Logger.Error(ex, "ForegroundGame.Polled"); }

            var (active, misses) = ForegroundGamePolicy.Next(IsActive, _misses, reading);
            _misses = misses;
            if (active == IsActive) return;

            IsActive = active;
            // O estado do shell vai junto no log: é o que diz como o Windows vê
            // o jogo sem borda (o detector antigo só aceita 3 e 4).
            if (active)
            {
                GameName = name;
                Logger.Info($"Jogo na frente: {name} (estado do shell {ReadShellState()}) — pausando tarefas de fundo do app");
            }
            else
            {
                Logger.Info($"Jogo saiu da frente ({GameName}) — retomando tarefas de fundo do app");
                GameName = null;
            }

            try { Changed?.Invoke(active); }
            catch (Exception ex) { Logger.Error(ex, "ForegroundGame.Changed"); }
        }

        private static int ReadShellState()
        {
            try { return MemoryNative.SHQueryUserNotificationState(out int s) == 0 ? s : -1; }
            catch { return -1; }
        }

        /// <summary>
        /// A janela da frente é de um jogo? Só leitura: nada é escrito no jogo.
        /// Chame na thread de UI (o nome do processo fica em cache por janela).
        /// </summary>
        internal static bool ForegroundLooksLikeGame(out IntPtr hwnd, out string name)
        {
            name = "";
            hwnd = MemoryNative.GetForegroundWindow();
            if (hwnd == IntPtr.Zero || !MemoryNative.IsWindowVisible(hwnd)) return false;

            MemoryNative.GetWindowThreadProcessId(hwnd, out int pid);
            if (pid <= 4 || pid == Environment.ProcessId) return false;

            // Cache por (janela, PID): um PID reciclado em outra janela relê o nome.
            if (hwnd != _cachedHwnd || pid != _cachedPid)
            {
                _cachedHwnd = hwnd;
                _cachedPid = pid;
                _cachedName = MemoryOptimizerService.ProcessNameOf(pid);
            }
            name = _cachedName;

            IntPtr prev = MemoryOptimizerService.TrySetPerMonitorDpi();
            try
            {
                return MemoryOptimizerService.ReadWindowFacts(hwnd, pid, name) is WindowFacts f
                       && ForegroundGamePolicy.IsGameInFront(f);
            }
            finally { MemoryOptimizerService.RestoreDpi(prev); }
        }
    }
}
