namespace PCOptimizer.Services
{
    /// <summary>
    /// Regras do detector de "jogo na frente" (ForegroundGameService), sem
    /// Windows, para poderem ser cobertas por teste.
    /// </summary>
    public static class ForegroundGamePolicy
    {
        /// <summary>
        /// A janela da frente é de um jogo — em tela cheia exclusiva, sem borda
        /// ou, para jogo conhecido, até em janela? Navegador em F11, player,
        /// apresentação, acesso remoto, launcher e o shell ficam de fora.
        /// </summary>
        public static bool IsGameInFront(WindowFacts w) =>
            !w.Minimized
            && MemoryOptimizerPolicy.IsGameLikeWindow(w)
            // A classe de janela de motor (SDL, Unity…) conta em qualquer tamanho
            // no otimizador de memória; aqui, em janela comum, só para jogo
            // conhecido — senão apps como o scrcpy virariam "jogo na frente".
            && (MemoryOptimizerPolicy.IsKnownGameProcess(w.OwnerName) || CoversMonitorBorderless(w))
            && MemoryOptimizerPolicy.CanLatchAsGame(w.OwnerName)
            && GameBoostPolicy.IsPlausibleAutoTarget(MemoryOptimizerPolicy.StripExe(w.OwnerName));

        /// <summary>Sem barra de título e do tamanho do monitor (2 px de folga para DPI).</summary>
        private static bool CoversMonitorBorderless(WindowFacts w) =>
            (w.Style & MemoryOptimizerPolicy.WS_CAPTION) != MemoryOptimizerPolicy.WS_CAPTION
            && w.Monitor.Width > 0 && w.Monitor.Height > 0
            && w.Rect.Width >= w.Monitor.Width - 2 && w.Rect.Height >= w.Monitor.Height - 2;

        /// <summary>Leituras negativas seguidas para considerar que o jogo saiu da frente.</summary>
        public const int MissesToLeave = 2;

        /// <summary>
        /// Histerese: entra na 1ª leitura positiva e só sai depois de
        /// <see cref="MissesToLeave"/> negativas seguidas — um Win+G ou um
        /// alt-tab rápido não fica alternando pausa e retomada.
        /// </summary>
        public static (bool Active, int Misses) Next(bool active, int misses, bool reading)
        {
            if (reading) return (true, 0);
            if (!active) return (false, 0);
            int m = misses + 1;
            return m >= MissesToLeave ? (false, 0) : (true, m);
        }
    }
}
