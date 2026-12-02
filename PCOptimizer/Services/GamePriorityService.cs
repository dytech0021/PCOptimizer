using Microsoft.Win32;

namespace PCOptimizer.Services
{
    /// <summary>
    /// "Prioridade de jogos": deixa a tarefa "Games" do MMCSS no PADRÃO do
    /// Windows (categoria Medium, prioridade 2, E/S normal, GPU 8).
    ///
    /// Versões antigas gravavam categoria "High" e E/S "High". Quase tudo era
    /// placebo (GPU Priority e SFIO Priority não são usados pelo Windows), e a
    /// única parte com efeito era arriscada: threads de jogo registradas no
    /// MMCSS subiam para a faixa 23–26, a do áudio profissional, e podiam tirar
    /// CPU do áudio e da entrada. Rodar este item agora desfaz isso.
    ///
    /// SystemResponsiveness não é tocado: quem cuida dele é o Controle de CPU
    /// (nível Agressivo), com a própria recuperação.
    /// </summary>
    public static class GamePriorityService
    {
        public static bool RestoreDefaults()
        {
            try
            {
                using var games = Registry.LocalMachine.CreateSubKey(
                    @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games");
                if (games == null) return false;
                games.SetValue("GPU Priority", 8, RegistryValueKind.DWord);
                games.SetValue("Priority", 2, RegistryValueKind.DWord);
                games.SetValue("Scheduling Category", "Medium", RegistryValueKind.String);
                games.SetValue("SFIO Priority", "Normal", RegistryValueKind.String);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
