using System;
using System.Diagnostics;
using System.Windows.Media;
using PCOptimizer.Services;

namespace PCOptimizer.Views
{
    /// <summary>
    /// Mede o desenho da janela enquanto uma barra está na mão. O que trava o botão
    /// da barra depende da placa de vídeo e do monitor de cada PC: se a tela
    /// engasgar, o log diz em qual barra e por quanto tempo.
    /// </summary>
    internal sealed class DrawMeter(string name)
    {
        private const double NoticeableMs = 100;

        private readonly Stopwatch _clock = new();
        private double _last, _worst;
        private int _frames;
        private bool _on;

        public void Run(bool on)
        {
            if (on == _on) return;
            _on = on;
            if (on)
            {
                (_last, _worst, _frames) = (0, 0, 0);
                _clock.Restart();
                CompositionTarget.Rendering += OnFrame;
                return;
            }
            CompositionTarget.Rendering -= OnFrame;
            if (_worst >= NoticeableMs)
                Logger.Warn($"Desenho da barra/{name}: parou por até {_worst:N0} ms " +
                            $"({_frames} quadros em {_clock.ElapsedMilliseconds} ms)");
        }

        private void OnFrame(object? sender, EventArgs e)
        {
            double now = _clock.Elapsed.TotalMilliseconds;
            _worst = Math.Max(_worst, now - _last);
            _last = now;
            _frames++;
        }
    }
}
