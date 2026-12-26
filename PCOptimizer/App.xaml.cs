using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using PCOptimizer.Services;
using PCOptimizer.Views;

namespace PCOptimizer
{
    public partial class App : Application
    {
        private BrightnessWindow? _brightnessWindow;
        private bool _firstHide = true;
        /// <summary>Barra transparente e vigia remoto pausados por jogo na frente.</summary>
        private static bool _backgroundPaused;

        protected override void OnStartup(StartupEventArgs e)
        {
            if (HandleUpdateInstall(e.Args)) return;

            base.OnStartup(e);

            // Log de diagnóstico + captura global de exceções não tratadas.
            // Precisa vir cedo para registrar qualquer falha na inicialização.
            Logger.Init();
            HookGlobalExceptions();
            ExeGuard.Hold();

            SettingsService.Load();

            // ANTES de qualquer outra coisa: se o app foi morto com o Turbo de
            // Jogo ativo, há processos presos nos E-cores esperando restauração.
            BoostStateStore.RestoreOrphansFromPreviousRun();
            CoreReserveService.RestoreOrphansFromPreviousRun();
            // Ouve o detector de jogo direto (só ouve; quem liga o detector é o
            // bloco abaixo ou a caixa do card).
            CoreReserveService.Initialize();

            // O perfil de CPU é PERSISTENTE por escolha do usuário: não se
            // desfaz ao fechar. Aqui só descobrimos se ele ficou ativo da
            // sessão anterior, para o painel avisar — nada é revertido.
            CpuTuningService.DetectActiveFromPreviousRun();

            ThemeManager.Initialize();
            TrayService.Initialize();

            // Reaplica gama/temperatura/RGB salvos (a gamma ramp se perde no reboot).
            GammaRampService.RestoreFromSettings();

            // Se o PC reiniciou dentro do Modo Acesso Remoto, o vigia volta junto
            // — senão o Windows religaria HDR/gamut largo e a imagem remota
            // voltaria a sair saturada.
            // As correções AUTOMÁTICAS de HDR/cor piscavam a tela e foram
            // removidas. Desliga as opções herdadas de versões antigas para
            // ninguém continuar preso no ciclo — agora tudo é pelo botão manual
            // "Corrigir cor agora" na janela 🔬.
            if (SettingsService.Current.KeepSdrMode || SettingsService.Current.KeepHdrOff)
            {
                SettingsService.Current.KeepSdrMode = false;
                SettingsService.Current.KeepHdrOff  = false;
                SettingsService.Save();
            }

            if (RemoteAccessService.GuardNeeded())
            {
                RemoteAccessService.ResetGuardBudget();
                RemoteAccessService.StartGuard();
            }

            // Correção de cor por evento de mudança de vídeo (acesso remoto)
            if (SettingsService.Current.AutoFixColorOnDisplayChange)
                RemoteAccessService.SetAutoFixHook(true);

            // Sair da frente dos jogos: durante um jogo em tela cheia, tudo o que
            // roda em segundo plano é invisível — pausar libera CPU para o jogo.
            // O detector de tela cheia serve a dois recursos: pausar as tarefas de
            // fundo e ligar o Turbo de Jogo. Basta um deles estar ativo.
            if (SettingsService.Current.GameAwareMode || SettingsService.Current.GameBoostEnabled
                || SettingsService.Current.CoreReserveAuto)
            {
                GameAwarenessService.GameStateChanged += OnGameStateChanged;
                GameAwarenessService.Start();
            }

            // Jogo na frente INCLUSIVE sem borda (o detector acima só vê tela
            // cheia exclusiva). Só faz o app sair da frente — não liga o Turbo.
            if (SettingsService.Current.GameAwareMode)
            {
                ForegroundGameService.Changed += _ => ApplyBackgroundPause();
                // A cada leitura com jogo na frente (não só na entrada: a histerese
                // não avisa de novo num alt-tab curto), a janela de brilho sai de
                // cima do jogo. Cobre o caminho comum Steam → Jogar, em que ela já
                // estava sem foco quando o jogo apareceu.
                ForegroundGameService.Polled += reading =>
                {
                    if (reading && _brightnessWindow is { IsVisible: true, IsActive: false } w)
                        w.HideIfGameInFront();
                };
                ForegroundGameService.Start();
            }

            // Otimizador de memória: lembra jogos vistos em tela cheia (só lê o
            // detector) e o automático só cria timer se estiver ligado.
            MemoryOptimizerService.Initialize();
            MemoryOptimizerService.ApplyAutoSetting();
            TrayService.OptimizeMemoryRequested += OnTrayOptimizeMemory;
            TrayService.KeyboardSettingsRequested += () =>
            {
                if (MainWindow is not PCOptimizer.MainWindow w) return;
                if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
                w.Show();
                w.Activate();
                w.ShowKeyboardSection();
            };

            TrayService.ShowBrightnessRequested += ToggleBrightnessWindow;
            TrayService.ExitRequested += Shutdown;
            HotkeyService.HotkeyPressed += ToggleBrightnessWindow;

            StartMonitorPrewarm();

            // Exibe a janela flutuante de brilho automaticamente ao abrir
            if (MainWindow != null)
                MainWindow.Loaded += (_, _) => ToggleBrightnessWindow();
        }

        private System.Windows.Threading.DispatcherTimer? _monitorPrewarm;

        /// <summary>
        /// Lê os monitores em segundo plano ao abrir o app e depois de cada
        /// mudança de vídeo, para a janela de brilho já encontrar tudo pronto. A
        /// espera junta mudanças seguidas e deixa o vídeo assentar.
        /// </summary>
        private void StartMonitorPrewarm()
        {
            _monitorPrewarm = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _monitorPrewarm.Tick += async (_, _) =>
            {
                _monitorPrewarm.Stop();
                // Com jogo aberto, nada de conversa com os monitores: a leitura
                // fica para quando a janela for aberta.
                if (GameAwarenessService.IsGameRunning || ForegroundGameService.IsActive) return;
                try
                {
                    await System.Threading.Tasks.Task.Run(MonitorService.GetMonitorEntries);
                    MonitorService.PersistModels();
                }
                catch (Exception ex) { Logger.Error(ex, "MonitorPrewarm"); }
            };
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) =>
                Dispatcher.BeginInvoke(() => { _monitorPrewarm.Stop(); _monitorPrewarm.Start(); });
            _monitorPrewarm.Start();
        }

        /// <summary>
        /// Pausa/retoma o que roda em segundo plano conforme entra e sai de jogo.
        /// Só timers e prioridade: nenhum efeito já aplicado é desfeito, então o
        /// usuário não perde brilho, luz noturna nem barra transparente.
        /// </summary>
        private static void OnGameStateChanged(bool gameRunning)
        {
            try
            {
                // Duas responsabilidades independentes, cada uma com sua opção
                if (SettingsService.Current.GameBoostEnabled)
                    GameBoostService.OnGameStateChanged(gameRunning);

                if (!SettingsService.Current.GameAwareMode) return;

                if (gameRunning)
                {
                    SoftwareBrightnessService.Pause();
                    NightLightService.Pause();
                }
                else
                {
                    SoftwareBrightnessService.Resume();
                    NightLightService.Resume();
                }
                ApplyBackgroundPause();
            }
            catch (Exception ex) { Logger.Error(ex, "OnGameStateChanged"); }
        }

        /// <summary>
        /// Barra transparente (reaplicada a cada 2 s) e vigia do acesso remoto
        /// pausam com jogo na frente — em tela cheia exclusiva OU sem borda.
        /// Só age na mudança de estado, para os dois detectores não se atropelarem.
        /// </summary>
        private static void ApplyBackgroundPause()
        {
            try
            {
                if (!SettingsService.Current.GameAwareMode) return;
                bool pause = GameAwarenessService.IsGameRunning || ForegroundGameService.IsActive;
                if (pause == _backgroundPaused) return;
                _backgroundPaused = pause;

                if (pause)
                {
                    TaskbarTransparencyService.Pause();
                    RemoteAccessService.Pause();
                }
                else
                {
                    TaskbarTransparencyService.Resume();
                    RemoteAccessService.Resume();
                }
            }
            catch (Exception ex) { Logger.Error(ex, "ApplyBackgroundPause"); }
        }

        /// <summary>
        /// Captura exceções não tratadas das três fontes possíveis numa app WPF:
        /// thread de UI (Dispatcher), threads de fundo (AppDomain) e Tasks sem
        /// await observado. Tudo vai para o log. Na thread de UI marcamos como
        /// tratado para o app não fechar de imediato sem registrar.
        /// </summary>
        private static bool _showingError;

        private static void ShowUnexpectedError(Exception ex)
        {
            if (_showingError) return;   // um erro que se repete não empilha avisos
            _showingError = true;
            try
            {
                MessageBox.Show(
                    ExeGuard.IsMissingProgramPart(ex)
                        ? "Uma parte do PC Optimizer não pôde ser carregada. Isso acontece quando o " +
                          "programa é trocado, movido ou tem os temporários apagados enquanto está aberto.\n\n" +
                          "Feche o PC Optimizer (também na bandeja, perto do relógio) e abra de novo."
                        : "Ocorreu um erro inesperado:\n\n" + ex.Message +
                          "\n\nO erro foi registrado no log (clique no selo de versão " +
                          "para copiá-lo e mandar pro suporte).",
                    "PC Optimizer", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch { /* UI indisponível — só o log */ }
            finally { _showingError = false; }
        }

        private void HookGlobalExceptions()
        {
            DispatcherUnhandledException += (_, ex) =>
            {
                Logger.Error(ex.Exception, "DispatcherUnhandledException (UI)");
                // Segura o erro: sem isso o app FECHA em silêncio. Melhor mostrar
                // o problema e seguir vivo (o log completo fica no selo de versão).
                ex.Handled = true;
                ShowUnexpectedError(ex.Exception);
            };

            // A bandeja é WinForms, com tratamento próprio: sem isto o erro abre a
            // caixa crua "Microsoft .NET" e não vai para o log. Tem de vir antes
            // de qualquer janela WinForms.
            System.Windows.Forms.Application.SetUnhandledExceptionMode(
                System.Windows.Forms.UnhandledExceptionMode.CatchException);
            System.Windows.Forms.Application.ThreadException += (_, ex) =>
            {
                Logger.Error(ex.Exception, "ThreadException (bandeja)");
                ShowUnexpectedError(ex.Exception);
            };

            AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
            {
                if (ex.ExceptionObject is Exception e)
                    Logger.Error(e, "AppDomain.UnhandledException (terminating="
                        + ex.IsTerminating + ")");
                else
                    Logger.Error("Exceção não-CLR não tratada: " + ex.ExceptionObject);
            };

            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, ex) =>
            {
                Logger.Error(ex.Exception, "UnobservedTaskException");
                ex.SetObserved();
            };
        }

        private bool HandleUpdateInstall(string[] args)
        {
            string? processPath = Environment.ProcessPath;

            // Case 1: launched by the updater with --install-over (new update mechanism)
            int idx = Array.IndexOf(args, "--install-over");
            if (idx >= 0 && idx + 2 < args.Length && !string.IsNullOrEmpty(processPath))
            {
                string targetPath = args[idx + 1];
                int.TryParse(args[idx + 2], out int oldPid);
                InstallSelfOver(processPath, targetPath, oldPid, showUi: false);
                Shutdown();
                return true;
            }

            // Case 2: user double-clicked the .new file directly
            if (processPath?.EndsWith(".new", StringComparison.OrdinalIgnoreCase) == true)
            {
                InstallSelfOver(processPath, processPath[..^4], oldPid: -1, showUi: true);
                Shutdown();
                return true;
            }

            // Case 3: leftover .new file from a previous failed update attempt.
            // Só aplica se o .new for realmente mais novo — relançar cegamente
            // causava loop infinito (o app nunca abria) quando a troca falhava.
            if (!args.Contains("--updated") && !string.IsNullOrEmpty(processPath))
            {
                string pending = processPath + ".new";
                if (File.Exists(pending))
                {
                    if (IsNewerVersion(pending, processPath))
                    {
                        UpdaterService.ApplyAndRestart(pending);
                        Shutdown();
                        return true;
                    }
                    // .new igual/antigo/corrompido — limpa e abre normalmente
                    try { File.Delete(pending); } catch { }
                }
            }

            return false;
        }

        private static bool IsNewerVersion(string candidatePath, string currentPath)
        {
            try
            {
                var cand = FileVersionInfo.GetVersionInfo(candidatePath);
                var curr = FileVersionInfo.GetVersionInfo(currentPath);
                return Version.TryParse(cand.FileVersion ?? "", out var vNew) &&
                       Version.TryParse(curr.FileVersion ?? "", out var vCur) &&
                       vNew > vCur;
            }
            catch { return false; }
        }

        private static void InstallSelfOver(string sourcePath, string targetPath, int oldPid, bool showUi)
        {
            if (oldPid > 0)
            {
                try { using var p = Process.GetProcessById(oldPid); p.WaitForExit(30_000); }
                catch { }
                Thread.Sleep(1000);
            }
            else
            {
                // Short wait so the caller process has time to exit
                Thread.Sleep(2000);
            }

            for (int attempt = 0; attempt < 15; attempt++)
            {
                try
                {
                    File.Move(sourcePath, targetPath, overwrite: true);
                    StartUpdated(targetPath);
                    return;
                }
                catch
                {
                    if (showUi && attempt == 0)
                        MessageBox.Show(
                            "Feche o PC Optimizer antes de continuar a atualização.",
                            "Atualizando PC Optimizer",
                            MessageBoxButton.OK,
                            MessageBoxImage.Information);
                    Thread.Sleep(1000);
                }
            }

            // O Move falha quando este exe single-file em execução não pode ser
            // renomeado — mas LER o próprio arquivo é sempre permitido: copia o
            // conteúdo por cima do alvo. O .new que sobra é limpo no próximo
            // startup (Case 3 compara versões e apaga).
            try { File.Copy(sourcePath, targetPath, overwrite: true); }
            catch { }

            StartUpdated(targetPath);
        }

        private static void StartUpdated(string targetPath)
        {
            try
            {
                // --updated evita que o Case 3 redetecte o .new e entre em loop
                var psi = new ProcessStartInfo { FileName = targetPath, UseShellExecute = false };
                psi.ArgumentList.Add("--updated");
                Process.Start(psi);
            }
            catch { }
        }

        internal void InitHotkey(Window window)
        {
            HotkeyService.Initialize(window);
        }

        internal void ToggleBrightnessWindow()
        {
            if (_brightnessWindow == null || !_brightnessWindow.IsLoaded)
            {
                _brightnessWindow = new BrightnessWindow();
                _brightnessWindow.Owner = MainWindow;
            }

            if (_brightnessWindow.IsVisible)
            {
                _brightnessWindow.Hide();
                if (_firstHide)
                {
                    _firstHide = false;
                    TrayService.ShowBalloonTip("PC Optimizer",
                        $"Brilho e Contraste minimizado para a bandeja.\nUse {SettingsService.Current.HotkeyDisplay} para abrir.");
                }
            }
            else
            {
                _brightnessWindow.Show();
                _brightnessWindow.Activate();
            }
        }

        /// <summary>
        /// "Otimizar memória" pela bandeja: mesmas áreas do card, sem as manuais
        /// (cache completo e memória modificada), e o resultado num balão.
        /// </summary>
        private static async void OnTrayOptimizeMemory()
        {
            try
            {
                var r = await MemoryOptimizerService.OptimizeAsync(
                    SettingsService.Current.MemoryOps, MemoryTrigger.Tray);
                TrayService.ShowBalloonTip("Memória", r.Text);
            }
            catch (Exception ex) { Logger.Error(ex, "OnTrayOptimizeMemory"); }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            // O perfil de CPU NÃO é desfeito aqui de propósito: ele vale até o
            // usuário desativar no painel, mesmo com o programa fechado.

            // PRIMEIRO: devolve os programas confinados nos E-cores. Se isto não
            // rodar, eles ficariam lentos até o próximo reboot.
            try { GameBoostService.ReleaseAll("app encerrando"); }
            catch (Exception ex) { Logger.Error(ex, "OnExit/GameBoost"); }
            try { CoreReserveService.ReleaseAll("app encerrando"); }
            catch (Exception ex) { Logger.Error(ex, "OnExit/CoreReserve"); }

            // O automático da memória não deve disparar no meio do encerramento.
            try { MemoryOptimizerService.Stop(); }
            catch (Exception ex) { Logger.Error(ex, "OnExit/MemoryOptimizer"); }

            // Devolve a prioridade de memória dos programas que o nível Agressivo
            // ou Máximo baixou — ela não deve sobreviver ao app.
            try { MemoryOptimizerService.RestoreMemoryPriorities(block: true); }
            catch (Exception ex) { Logger.Error(ex, "OnExit/MemoryPriorities"); }

            ForegroundGameService.Stop();

            // Restaura a barra de tarefas ao padrão (o efeito só vale com o app aberto).
            TaskbarTransparencyService.Stop();
            HotkeyService.Dispose();
            TrayService.Dispose();
            base.OnExit(e);
        }
    }
}
