using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace PCOptimizer.Services
{
    /// <summary>
    /// Leva o valor de uma barra até um dispositivo que pode ser lento, fora da
    /// thread de UI. Só o valor MAIS RECENTE interessa: o que mudou durante um
    /// envio é pulado, então o dispositivo nunca fica mais que um envio atrás.
    ///
    /// Monitor pelo cabo (DDC/CI) às vezes aceita o comando e não obedece. Com
    /// <paramref name="confirmAfterMs"/>, o último valor é reenviado quando a barra
    /// para — é o que garante que o brilho termina onde a barra está.
    /// </summary>
    public sealed class LatestValueSender(string name, Func<int, bool> send, int confirmAfterMs = 0)
    {
        private readonly object _gate = new();
        private int _wanted;
        private bool _running;

        public void Post(int value)
        {
            lock (_gate)
            {
                _wanted = value;
                Monitor.Pulse(_gate);          // acorda a espera da confirmação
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
            long total = 0, worst = 0;
            while (true)
            {
                int value;
                bool confirming = false;
                lock (_gate)
                {
                    if (sent == _wanted)
                    {
                        // Parado no valor certo: espera um pouco por outro movimento.
                        if (Monitor.Wait(_gate, Math.Max(confirmAfterMs, 150)) || sent != _wanted) continue;
                        confirming = confirmAfterMs > 0;
                        if (!confirming) { _running = false; break; }
                    }
                    value = _wanted;
                }

                var clock = Stopwatch.StartNew();
                bool ok = false;
                try { ok = send(value); }
                catch (Exception ex) { Logger.Error(ex, "Envio/" + name); }
                clock.Stop();
                sent = value;

                if (confirming)
                    lock (_gate)
                    {
                        if (_wanted != value) continue;   // mexeu de novo: segue
                        _running = false;
                        break;
                    }
                count++;
                if (!ok) failures++;
                total += clock.ElapsedMilliseconds;
                worst = Math.Max(worst, clock.ElapsedMilliseconds);
            }
            // O tempo de cada envio depende do monitor: sem isto no log, só dá para adivinhar.
            if (count >= 5 || failures > 0)
                Logger.Info($"Brilho/{name}: {count} envio(s), média {total / Math.Max(1, count)} ms, " +
                            $"pior {worst} ms, {failures} falha(s), final {sent}%");
        }
    }
}
