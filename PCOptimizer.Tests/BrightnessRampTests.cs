using PCOptimizer.Services;
using Xunit;

namespace PCOptimizer.Tests;

public sealed class BrightnessRampTests
{
    [Theory]
    [InlineData(0, 100, true, 14)]     // ~0,2 s a 60 por segundo
    [InlineData(100, 0, true, 14)]
    [InlineData(0, 100, false, 6)]     // ~0,3 s pelo cabo
    [InlineData(80, 20, false, 5)]
    public void ChegaExatamenteNoAlvoSemPassarDele(double from, double to, bool smooth, int maxSteps)
    {
        double v = from;
        int steps = 0;
        while (v != to)
        {
            double n = BrightnessRamp.Next(v, to, smooth);
            Assert.True(to > from ? n > v && n <= to : n < v && n >= to);
            v = n;
            Assert.True(++steps <= maxSteps);
        }
    }

    [Theory]
    [InlineData(50, 53)]
    [InlineData(50, 44)]
    public void ArrasteNormalPeloCaboVaiDireto(double from, double to) =>
        Assert.Equal(to, BrightnessRamp.Next(from, to, smooth: false));

    [Fact]
    public void NoAlvoFicaParado() => Assert.Equal(51, BrightnessRamp.Next(51, 51, true));
}
