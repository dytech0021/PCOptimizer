using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace PCOptimizer.Services
{
    /// <summary>
    /// Leva o valor de uma barra até um monitor que pode ser lento, fora da thread
    /// de UI. Só o valor MAIS RECENTE interessa: o que mudou durante um envio é
    /// pulado, então o monitor nunca fica mais que um envio atrás.
    ///
    /// Depois de cada envio há uma folga, proporcional ao tempo que ele levou. Enquanto
    /// um comando está em andamento o desenho da tela pode ficar preso; com envios
    /// colados, o botão da barra para debaixo do mouse.
    ///
    /// Quando a barra para, <paramref name="settle"/> recebe o valor final uma vez.
    /// </summary>
    public sealed class LatestValueSender(string name, Func<int, bool> send,
                                          Func<int, bool> settle, int settleAfterMs)
    {
        private const int HeldLimitMs = 10_000;

        private readonly object _gate = new();
        private int _wanted;
        private bool _running, _held;

        /// <summary>Tempo mínimo entre o começo de um envio e o do próximo.</summary>
        public int MinIntervalMs { get; set; }

        /// <summary>A folga depois de cada envio, em múltiplos do tempo que ele levou.</summary>
        public int Rest { get; set; } = 1;

        /// <summary>A barra está na mão: o valor final espera ela ser solta.</summary>
        public bool Held
        {
            set { lock (_gate) { _held = value; Monitor.Pulse(_gate); } }
        }

        public void Post(int value)
        {
            lock (_gate)
            {
                _wanted = value;
                Monitor.Pulse(_gate);          // acorda a espera do valor final
                if (_running) return;
                _running = true;
            }
            _ = Task.Factory.StartNew(Run, CancellationToken.None,
                                      TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        private void Run()
        {
            int? sent = null;
            int count = 0, failures = 0;
            long total = 0, worst = 0, settling = 0;
            while (true)
            {
                int value;
                bool last = false;
                lock (_gate)
                {
                    if (sent == _wanted)
                    {
                        // Parado no valor certo: espera outro movimento ou, com a barra
                        // na mão, que ela seja solta (com limite, para nunca ficar preso).
                        bool held = _held;
                        if (Monitor.Wait(_gate, held ? HeldLimitMs : settleAfterMs)
                            || sent != _wanted || _held != held) continue;
                        last = true;
                    }
                    value = _wanted;
                }

                var clock = Stopwatch.StartNew();
                bool ok = false;
                try { ok = (last ? settle : send)(value); }
                catch (Exception ex) { Logger.Error(ex, "Envio/" + name); }
                int took = (int)clock.ElapsedMilliseconds;
                sent = value;
                if (!ok) failures++;

                if (last)
                    lock (_gate)
                    {
                        if (_wanted != value) continue;   // mexeu de novo: segue
                        _running = false;
                        settling = took;
                        break;
                    }

                count++;
                total += took;
                worst = Math.Max(worst, took);

                int pause = Math.Max(took * Rest, MinIntervalMs - took);
                if (pause >= 5) Thread.Sleep(pause);
            }
            // O tempo de cada envio depende do monitor: sem isto no log, só dá para adivinhar.
            if (count >= 5 || failures > 0)
                Logger.Info($"Brilho/{name}: {count} envio(s), média {total / Math.Max(1, count)} ms, " +
                            $"pior {worst} ms, {failures} falha(s), final {sent}% em {settling} ms");
        }
    }
}
