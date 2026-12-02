namespace PCOptimizer.Services
{
    /// <summary>
    /// "Rede": limpa o cache de DNS. Só isso, de propósito.
    ///
    /// Antes também rodava "netsh int ip reset" e "netsh winsock reset" — isso é
    /// REPARO, não otimização: apaga IP, gateway e DNS configurados à mão e
    /// exige reiniciar, sem ganho nenhum para jogo (o Dota usa UDP pelo relay da
    /// Steam). Para consertar a rede, o Windows tem Configurações > Rede e
    /// Internet > Configurações de rede avançadas > Redefinição de rede. As
    /// outras linhas (autotuning, RSS) só regravavam o padrão do Windows, e o
    /// "chimney" é obsoleto.
    /// </summary>
    public static class NetworkOptimizer
    {
        public static bool Optimize() =>
            ProcessRunner.Run("ipconfig", "/flushdns", 10000);
    }
}
