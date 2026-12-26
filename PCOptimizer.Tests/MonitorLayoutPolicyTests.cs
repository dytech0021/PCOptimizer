using System.Collections.Generic;
using PCOptimizer.Services;
using Xunit;

namespace PCOptimizer.Tests;

/// <summary>
/// Trava as contas do "deixar só esta tela": errar aqui devolve os monitores
/// fora do lugar ao reativar.
/// </summary>
public sealed class MonitorLayoutPolicyTests
{
    private const string A = @"\\.\DISPLAY1", B = @"\\.\DISPLAY2", C = @"\\.\DISPLAY3";
    private static readonly MonitorMode Ultrawide = new(3440, 1440, 174, 0, 0);
    private static readonly MonitorMode Esquerda = new(1920, 1080, 60, -1920, 200);
    private static readonly MonitorMode EmPe = new(1080, 1920, 60, 3440, -240, 1);
    private static readonly Dictionary<string, MonitorMode> Nada = new();

    [Fact]
    public void GravaELePosicaoNegativaEOrientacao()
    {
        foreach (var m in new[] { Ultrawide, Esquerda, EmPe })
            Assert.Equal(m, MonitorMode.Parse(m.Format()));
    }

    [Fact]
    public void LeOFormatoAntigoSemOrientacao() =>
        Assert.Equal(Esquerda, MonitorMode.Parse("1920x1080x60x-1920x200"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0x0x60x0x0")]
    [InlineData("1920x1080")]
    [InlineData("1920xabcx60x0x0")]
    public void RegistroRuimNaoViraModo(string? text) => Assert.Null(MonitorMode.Parse(text));

    [Fact]
    public void GuardaTodasNaPosicaoOriginal()
    {
        var agora = new Dictionary<string, MonitorMode> { [A] = Ultrawide, [B] = Esquerda, [C] = EmPe };
        var r = MonitorLayoutPolicy.MergeOriginal(Nada, null, agora, B, Esquerda);
        Assert.Equal(agora, r);
    }

    [Fact]
    public void TrocarDeTelaEscolhidaNaoPerdeOArranjo()
    {
        var original = new Dictionary<string, MonitorMode> { [A] = Ultrawide, [B] = Esquerda };
        // Só a B ativa, agora como principal em (0,0); o usuário escolhe a A.
        var agora = new Dictionary<string, MonitorMode> { [B] = Esquerda with { X = 0, Y = 0 } };
        Assert.Equal(original, MonitorLayoutPolicy.MergeOriginal(original, B, agora, A, Ultrawide));
    }

    [Fact]
    public void TelaLigadaDuranteOModoVoltaParaAsCoordenadasOriginais()
    {
        var original = new Dictionary<string, MonitorMode> { [A] = Ultrawide, [B] = Esquerda };
        var (dx, dy) = MonitorLayoutPolicy.Offset(original, B, Esquerda with { X = 0, Y = 0 });
        // Com a B em (0,0), a C em pé aparece deslocada; somar o desvio a devolve.
        Assert.Equal(EmPe, EmPe.Shift(-dx, -dy).Shift(dx, dy));
        var agora = new Dictionary<string, MonitorMode> { [C] = EmPe.Shift(-dx, -dy) };
        Assert.Equal(EmPe, MonitorLayoutPolicy.MergeOriginal(original, B, agora, B, Esquerda)[C]);
    }

    [Fact]
    public void SemModoAtivoNaoHaDesvio() =>
        Assert.Equal((0, 0), MonitorLayoutPolicy.Offset(Nada, null, null));

    [Fact]
    public void ArranjoRefeitoPorForaNaoDeslocaNada()
    {
        var original = new Dictionary<string, MonitorMode> { [A] = Ultrawide, [B] = Esquerda };
        Assert.Equal((0, 0), MonitorLayoutPolicy.Offset(original, B, Esquerda));
        var agora = new Dictionary<string, MonitorMode> { [A] = Ultrawide, [B] = Esquerda, [C] = EmPe };
        Assert.Equal(EmPe, MonitorLayoutPolicy.MergeOriginal(original, B, agora, A, Ultrawide)[C]);
    }
}
