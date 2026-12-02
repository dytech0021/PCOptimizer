using System;
using System.Diagnostics;

namespace PCOptimizer.Services
{
    public enum BootProcessorsResult { Removed, NothingToRemove, Failed }

    /// <summary>
    /// "Processadores no boot": REMOVE o limite de núcleos das opções de boot
    /// (numproc no BCD — o mesmo que MSCONFIG → Boot → Opções Avançadas →
    /// Número de Processadores).
    ///
    /// Sem esse valor o Windows já liga todos os núcleos, então gravar numproc
    /// nunca dá ganho. E era perigoso: as versões antigas gravavam
    /// Environment.ProcessorCount, que respeita a afinidade do próprio app —
    /// aberto preso a menos núcleos, ele gravava um número MENOR que o real e o
    /// Windows passava a iniciar com menos núcleos. Remover desfaz isso também.
    /// </summary>
    public static class BootConfigService
    {
        public static BootProcessorsResult RemoveProcessorLimit()
        {
            try
            {
                var psi = new ProcessStartInfo("bcdedit.exe", "/deletevalue {current} numproc")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                using var p = Process.Start(psi);
                if (p == null) return BootProcessorsResult.Failed;
                string output = (p.StandardOutput.ReadToEnd() + " " + p.StandardError.ReadToEnd()).Trim();
                if (!p.WaitForExit(10_000)) return BootProcessorsResult.Failed;

                if (p.ExitCode == 0)
                {
                    Logger.Info("Boot: limite de núcleos (numproc) removido");
                    return BootProcessorsResult.Removed;
                }
                // O app roda como administrador (app.manifest): a falha aqui é o
                // valor não existir — não havia limite para remover.
                Logger.Info($"Boot: nenhum limite de núcleos gravado ({output})");
                return BootProcessorsResult.NothingToRemove;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "BootConfig.RemoveProcessorLimit");
                return BootProcessorsResult.Failed;
            }
        }
    }
}
