using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace PCOptimizer.Services
{
    /// <summary>
    /// Brilho por software para monitores que não respondem a DDC/CI nem WMI
    /// (típico de monitor simples ligado por HDMI num desktop). Sobrepõe uma
    /// camada preta semitransparente e click-through SOBRE a área daquele monitor,
    /// escurecendo a imagem sem depender do hardware. É o mesmo princípio do overlay
    /// de luz noturna deste app, que já evita SetDeviceGammaRamp por ele falhar na
    /// maioria das GPUs modernas.
    ///
    /// Posicionamento: o app é PerMonitorV2, então rcMonitor (GetMonitorInfo) e
    /// SetWindowPos compartilham o mesmo espaço em pixels físicos — posicionamos
    /// direto, sem conversão de DPI.
    ///
    /// Limitação: só escurece (não aumenta o backlight) e pode ficar coberto por
    /// jogos em tela cheia exclusiva. Em janela/borderless funciona normalmente.
    /// </summary>
    public static class SoftwareBrightnessService
    {
        // Opacidade máxima do escurecimento (a 0% de brilho) — nunca preto total,
        // para o usuário sempre conseguir ver e voltar a subir o brilho.
        private const double MaxDim = 0.85;

        private sealed class Overlay
        {
            public DimWindow Window = null!;
            public int Percent = 100;
        }

        private static readonly object _lock = new();
        private static readonly Dictionary<string, Overlay> _overlays =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Último brilho de software aplicado a esse monitor (100 = sem escurecimento).</summary>
        public static int GetBrightness(string key)
        {
            lock (_lock)
                return _overlays.TryGetValue(key, out var o) ? o.Percent : 100;
        }

        /// <summary>
        /// Ajusta o escurecimento de software do monitor identificado por <paramref name="key"/>,
        /// posicionado em (left, top) com (width, height) em pixels físicos.
        /// percent 100 = sem escurecimento (overlay oculto); 0 = escurecimento máximo.
        /// </summary>
        public static bool SetBrightness(string key, int left, int top, int width, int height, double percent)
        {
            if (Application.Current == null) return false;
            if (!Application.Current.Dispatcher.CheckAccess())
                // Prioridade de entrada: não passa na frente do mouse nem do desenho
                // da barra que o usuário está arrastando.
                return Application.Current.Dispatcher.Invoke(
                    () => SetBrightness(key, left, top, width, height, percent),
                    System.Windows.Threading.DispatcherPriority.Input);

            percent = Math.Clamp(percent, 0, 100);

            Overlay ov;
            lock (_lock)
            {
                if (!_overlays.TryGetValue(key, out ov!))
                {
                    ov = new Overlay { Window = new DimWindow() };
                    _overlays[key] = ov;
                }
            }

            ov.Percent = (int)Math.Round(percent);

            // Brilho cheio: nada a escurecer — esconde o overlay.
            if (percent >= 100)
            {
                ov.Window.Hide();
                return true;
            }

            if (!ov.Window.Show(left, top, width, height, (100 - percent) / 100.0 * MaxDim)) return false;
            EnsureWatchdog();
            return true;
        }

        /// <summary>
        /// Reposiciona overlays depois de uma troca de resolução/topologia e remove
        /// os que pertenciam a monitores desconectados.
        /// </summary>
        public static void SynchronizeMonitors(IReadOnlyCollection<MonitorEntry> monitors)
        {
            if (Application.Current == null) return;
            if (!Application.Current.Dispatcher.CheckAccess())
            {
                Application.Current.Dispatcher.Invoke(() => SynchronizeMonitors(monitors));
                return;
            }

            var active = monitors.Where(m => m.IsSoftware)
                                 .Select(m => m.OverlayKey)
                                 .ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<Overlay> obsolete;
            lock (_lock)
            {
                obsolete = _overlays.Where(pair => !active.Contains(pair.Key))
                                    .Select(pair => pair.Value)
                                    .ToList();
                foreach (string key in _overlays.Keys.Where(k => !active.Contains(k)).ToList())
                    _overlays.Remove(key);
            }
            foreach (Overlay overlay in obsolete) overlay.Window.Dispose();

            foreach (MonitorEntry monitor in monitors)
                if (monitor.IsSoftware)
                    SetBrightness(monitor.OverlayKey, monitor.ScreenLeft, monitor.ScreenTop,
                        monitor.ScreenWidth, monitor.ScreenHeight, monitor.Brightness);
        }

        // ── Watchdog do topmost ───────────────────────────────────────────────
        // Quando outras janelas topmost do app (janela de brilho, principal…) são
        // fechadas/minimizadas, o Windows embaralha a z-order e o overlay pode
        // CAIR da banda topmost — as janelas do usuário passam a cobri-lo e o
        // escurecimento "some", parecendo que o brilho subiu sozinho. O watchdog
        // reafirma o topmost a cada 2 s enquanto houver escurecimento ativo.
        private static System.Windows.Threading.DispatcherTimer? _watchdog;

        // Em jogo de tela cheia o overlay está por baixo do jogo: reafirmar o
        // topmost não muda nada e só disputa CPU.
        private static bool _paused;

        public static void Pause() { _paused = true; _watchdog?.Stop(); }

        public static void Resume()
        {
            _paused = false;
            lock (_lock)
                foreach (var o in _overlays.Values)
                    if (o.Percent < 100 && o.Window.IsVisible) { EnsureWatchdog(); break; }
        }

        private static void EnsureWatchdog()
        {
            if (_paused) return;
            if (_watchdog == null)
            {
                _watchdog = new System.Windows.Threading.DispatcherTimer(
                    System.Windows.Threading.DispatcherPriority.Background)
                { Interval = TimeSpan.FromSeconds(2) };
                _watchdog.Tick += (_, _) =>
                {
                    bool anyActive = false;
                    lock (_lock)
                    {
                        foreach (var o in _overlays.Values)
                        {
                            if (o.Percent >= 100 || !o.Window.IsVisible) continue;
                            anyActive = true;
                            o.Window.BringToTop();
                        }
                    }
                    if (!anyActive) _watchdog!.Stop(); // nada ativo — não gasta ciclos
                };
            }
            _watchdog.Start();
        }

        /// <summary>Remove todo o escurecimento de software (todos os monitores).</summary>
        public static void ResetAll()
        {
            if (Application.Current == null) return;
            if (!Application.Current.Dispatcher.CheckAccess())
            {
                Application.Current.Dispatcher.Invoke(ResetAll);
                return;
            }
            lock (_lock)
            {
                foreach (var o in _overlays.Values)
                {
                    o.Window.Hide();
                    o.Percent = 100;
                }
            }
        }
    }
}
