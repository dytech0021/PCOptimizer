using System;
using System.Collections.Generic;
using System.Globalization;

namespace PCOptimizer.Services
{
    /// <summary>Modo e posição de uma tela na área de trabalho.</summary>
    public readonly record struct MonitorMode(int Width, int Height, int Hz, int X, int Y, int Orientation = 0)
    {
        public MonitorMode Shift(int dx, int dy) => this with { X = X + dx, Y = Y + dy };

        /// <summary>"LARGURAxALTURAxHZxPOSXxPOSYxORIENTAÇÃO" — o formato das configurações.</summary>
        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"{Width}x{Height}x{Hz}x{X}x{Y}x{Orientation}");

        /// <summary>Lê o formato atual e o antigo, de 5 campos (sem orientação).</summary>
        public static MonitorMode? Parse(string? text)
        {
            var p = (text ?? "").Split('x');
            if (p.Length is not (5 or 6)) return null;
            var n = new int[6];
            for (int i = 0; i < p.Length; i++)
                if (!int.TryParse(p[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n[i]))
                    return null;
            return n[0] > 0 && n[1] > 0 ? new MonitorMode(n[0], n[1], n[2], n[3], n[4], n[5]) : null;
        }
    }

    /// <summary>
    /// Contas do "deixar só esta tela", sem Windows, para serem cobertas por
    /// teste. A tela que fica vira a principal, e a principal do Windows está
    /// sempre em (0,0) — então tudo muda de lugar em relação ao arranjo
    /// original. O que se guarda é sempre a posição ORIGINAL.
    /// </summary>
    public static class MonitorLayoutPolicy
    {
        /// <summary>
        /// Quanto somar a uma posição atual para ter a original: a diferença entre
        /// onde a tela escolhida estava e onde está. Se o arranjo foi refeito por
        /// fora (Win + P), ela já voltou ao lugar e a diferença é zero.
        /// </summary>
        public static (int Dx, int Dy) Offset(IReadOnlyDictionary<string, MonitorMode> original, string? solo,
                                              MonitorMode? soloNow) =>
            solo != null && original.TryGetValue(solo, out var m)
                ? (m.X - (soloNow?.X ?? 0), m.Y - (soloNow?.Y ?? 0)) : (0, 0);

        /// <summary>
        /// Arranjo original depois de escolher <paramref name="target"/>. Trocar
        /// de tela escolhida não perde o arranjo: quem já estava guardado fica.
        /// </summary>
        public static Dictionary<string, MonitorMode> MergeOriginal(
            IReadOnlyDictionary<string, MonitorMode> original, string? solo,
            IReadOnlyDictionary<string, MonitorMode> attachedNow, string target, MonitorMode targetMode)
        {
            var (dx, dy) = Offset(original, solo,
                solo != null && attachedNow.TryGetValue(solo, out var now) ? now : null);
            var result = new Dictionary<string, MonitorMode>(original, StringComparer.OrdinalIgnoreCase);
            foreach (var (device, mode) in attachedNow)
                result.TryAdd(device, mode.Shift(dx, dy));
            result.TryAdd(target, targetMode);
            return result;
        }
    }
}
