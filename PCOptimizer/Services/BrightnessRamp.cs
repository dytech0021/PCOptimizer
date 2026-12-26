using System;

namespace PCOptimizer.Services
{
    /// <summary>
    /// Transição do brilho até o valor pedido: em vez de pular, anda uma fração
    /// do que falta a cada escrita. Num arraste normal a diferença é pequena e o
    /// valor vai direto, sem atraso; num clique ou predefinição, desliza.
    /// </summary>
    public static class BrightnessRamp
    {
        /// <param name="smooth">
        /// true: escrita instantânea (HDR, software), passos finos a ~60 por
        /// segundo. false: DDC/CI, ~50 ms por escrita — poucos passos, maiores.
        /// </param>
        public static double Next(double current, double target, bool smooth)
        {
            double left = target - current;
            if (Math.Abs(left) <= (smooth ? 0.6 : 6)) return target;
            return current + left * (smooth ? 0.35 : 0.5);
        }
    }
}
