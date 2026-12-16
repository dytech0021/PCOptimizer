using PCOptimizer.Services;
using Xunit;

namespace PCOptimizer.Tests;

/// <summary>
/// Trava os limiares do diagnóstico de RAM: um aviso errado manda o usuário
/// mexer na BIOS à toa; um aviso faltando esconde o problema real.
/// </summary>
public sealed class MemoryDiagnoseTests
{
    private const long GB = 1L << 30;

    [Fact]
    public void PenteUnicoDdr5ComProblemasGeraTodosOsAvisos()
    {
        // 1×16 GB DDR5 em 4800 (sem EXPO), iGPU pegando 3 GB, pool vazando
        var s = new MemoryHardwareService.Snapshot(1, "DDR5", 4800, 4800,
            16 * GB, 13 * GB, 8 * GB, 38, (long)(1.2 * GB));
        var d = MemoryHardwareService.Diagnose(s);

        Assert.Contains(d, x => !x.Ok && x.Text.StartsWith("Reservada"));
        Assert.Contains(d, x => !x.Ok && x.Text.StartsWith("Pool"));
        Assert.Contains(d, x => !x.Ok && x.Text.Contains("EXPO"));
        Assert.Contains(d, x => !x.Ok && x.Text.Contains("single channel"));
    }

    [Fact]
    public void PcSaudavelNaoGeraAviso()
    {
        var s = new MemoryHardwareService.Snapshot(2, "DDR5", 6000, 6000,
            32 * GB, 32 * GB - 200 * 1048576L, 24 * GB, 25, 400 * 1048576L);
        Assert.All(MemoryHardwareService.Diagnose(s), x => Assert.True(x.Ok, x.Text));
    }
}
