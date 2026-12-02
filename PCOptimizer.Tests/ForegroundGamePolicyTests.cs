using PCOptimizer.Services;
using Xunit;

namespace PCOptimizer.Tests;

/// <summary>
/// Trava o detector de "jogo na frente", que existe porque o Dota 2 em janela
/// sem borda nunca era detectado (o detector antigo só vê tela cheia exclusiva).
/// </summary>
public sealed class ForegroundGamePolicyTests
{
    private static readonly Rect32 Ultrawide = new(0, 0, 3440, 1440);
    private static readonly Rect32 Segundo = new(3440, 0, 5360, 1080);
    private const long Popup = 0x80000000, Caption = 0x00C00000, ThickFrame = 0x00040000;

    private static WindowFacts Win(string owner, string cls = "SDL_app", Rect32? rect = null, Rect32? mon = null,
                                   long style = Popup, long ex = 0, bool minimized = false)
        => new(rect ?? Ultrawide, mon ?? Ultrawide, true, minimized, false, false, style, ex, cls, owner, false);

    [Fact]
    public void DotaSemBordaNoUltrawideEstaNaFrente() =>
        Assert.True(ForegroundGamePolicy.IsGameInFront(Win("dota2")));

    [Fact]
    public void DotaNoSegundoMonitorTambem() =>
        Assert.True(ForegroundGamePolicy.IsGameInFront(Win("dota2", rect: Segundo, mon: Segundo)));

    [Fact]
    public void JogoConhecidoEmJanelaComBarraConta() =>
        Assert.True(ForegroundGamePolicy.IsGameInFront(
            Win("dota2", rect: new Rect32(100, 100, 1700, 1000), style: Caption | ThickFrame)));

    [Fact]
    public void JogoMinimizadoNaoEstaNaFrente() =>
        Assert.False(ForegroundGamePolicy.IsGameInFront(Win("dota2", minimized: true)));

    [Theory]
    [InlineData("chrome", "Chrome_WidgetWin_1")]          // vídeo em F11
    [InlineData("msedge", "Chrome_WidgetWin_1")]
    [InlineData("vlc", "Qt5QWindowIcon")]
    [InlineData("POWERPNT", "screenClass")]               // apresentação
    [InlineData("steamwebhelper", "SDL_app")]             // Big Picture
    [InlineData("explorer", "Progman")]                   // área de trabalho
    [InlineData("Discord", "Chrome_WidgetWin_1")]
    [InlineData("", "SDL_app")]                           // processo ilegível
    public void TelaCheiaQueNaoEJogoNaoConta(string owner, string cls) =>
        Assert.False(ForegroundGamePolicy.IsGameInFront(Win(owner, cls)));

    [Theory]
    [InlineData("scrcpy", "SDL_app")]                     // espelho de celular feito em SDL
    [InlineData("VTube Studio", "UnityWndClass")]         // app feito em Unity
    public void ClasseDeMotorEmJanelaComumSoContaParaJogoConhecido(string owner, string cls) =>
        Assert.False(ForegroundGamePolicy.IsGameInFront(
            Win(owner, cls, rect: new Rect32(100, 100, 900, 700), style: Caption | ThickFrame)));

    [Fact]
    public void SemBordaMasPequenaNaoConta() =>
        Assert.False(ForegroundGamePolicy.IsGameInFront(
            Win("scrcpy", "SDL_app", rect: new Rect32(100, 100, 900, 700), style: Popup)));

    [Fact]
    public void DoTamanhoDoMonitorMasComBarraNaoConta() =>
        Assert.False(ForegroundGamePolicy.IsGameInFront(
            Win("scrcpy", "SDL_app", style: Caption | ThickFrame)));

    [Fact]
    public void JogoDesconhecidoSemBordaContinuaDetectado() =>
        Assert.True(ForegroundGamePolicy.IsGameInFront(Win("JogoIndie", "SDL_app")));

    [Fact]
    public void JanelaMaximizadaComumNaoConta() =>
        Assert.False(ForegroundGamePolicy.IsGameInFront(Win("notepad", "Notepad", style: Caption | ThickFrame)));

    [Fact]
    public void SobreposicaoTransparenteNaoConta() =>
        Assert.False(ForegroundGamePolicy.IsGameInFront(Win("overlay", "Overlay", ex: 0x20)));

    [Fact]
    public void HistereseEntraNaPrimeiraLeitura() =>
        Assert.Equal((true, 0), ForegroundGamePolicy.Next(false, 0, true));

    [Fact]
    public void HistereseSoSaiDepoisDeDuasNegativas()
    {
        var s = ForegroundGamePolicy.Next(true, 0, false);       // alt-tab rápido
        Assert.Equal((true, 1), s);
        s = ForegroundGamePolicy.Next(s.Active, s.Misses, true); // voltou ao jogo
        Assert.Equal((true, 0), s);
        s = ForegroundGamePolicy.Next(s.Active, s.Misses, false);
        s = ForegroundGamePolicy.Next(s.Active, s.Misses, false);
        Assert.Equal((false, 0), s);
    }

    [Fact]
    public void ForaDoJogoContinuaFora() =>
        Assert.Equal((false, 0), ForegroundGamePolicy.Next(false, 0, false));
}
