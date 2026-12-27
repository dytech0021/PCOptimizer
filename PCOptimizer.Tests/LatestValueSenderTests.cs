using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using PCOptimizer.Services;
using Xunit;

namespace PCOptimizer.Tests;

/// <summary>Trava o que faz o brilho terminar onde a barra está, sem segurar a tela.</summary>
public sealed class LatestValueSenderTests
{
    private readonly ConcurrentQueue<int> _sent = new(), _settled = new();

    private LatestValueSender New(int settleAfterMs, Action<int>? during = null) => new("t",
        v => { during?.Invoke(v); _sent.Enqueue(v); return true; },
        v => { _settled.Enqueue(v); return true; }, settleAfterMs);

    [Fact]
    public void MonitorLentoPulaOsIntermediariosETerminaNoUltimo()
    {
        var s = New(100, _ => Thread.Sleep(30));
        for (int i = 1; i <= 100; i++) { s.Post(i); Thread.Sleep(2); }
        Thread.Sleep(500);
        Assert.Equal(100, _sent.Last());
        Assert.Equal(_sent.OrderBy(v => v), _sent);       // nunca volta para um valor antigo
        Assert.Equal(new[] { 100 }, _settled);
    }

    [Theory]
    [InlineData(1, 60)]
    [InlineData(2, 45)]
    public void DeixaFolgaParaATelaDesenharEntreUmEnvioEOutro(int rest, int maxBusyPercent)
    {
        var busy = new Stopwatch();
        var s = New(100, _ => { busy.Start(); Thread.Sleep(40); busy.Stop(); });
        s.Rest = rest;
        var all = Stopwatch.StartNew();
        for (int i = 1; all.ElapsedMilliseconds < 900; i++) { s.Post(i); Thread.Sleep(5); }
        Assert.InRange(busy.ElapsedMilliseconds, 40, all.ElapsedMilliseconds * maxBusyPercent / 100);
    }

    [Fact]
    public void RespeitaOIntervaloMinimo()
    {
        var s = New(100);
        s.MinIntervalMs = 100;
        for (int i = 1; i <= 100; i++) { s.Post(i); Thread.Sleep(5); }
        Assert.InRange(_sent.Count, 2, 9);
    }

    [Fact]
    public void ValorFinalVemUmaVezSoDepoisDeVariosArrastes()
    {
        var s = New(400);
        for (int arraste = 1; arraste <= 4; arraste++)
        {
            for (int i = 1; i <= 10; i++) { s.Post(arraste * 10 + i); Thread.Sleep(5); }
            Thread.Sleep(80);
        }
        Assert.Empty(_settled);
        Thread.Sleep(900);
        Assert.Equal(new[] { 50 }, _settled);
        s.Post(70);                                        // e volta a funcionar depois de parar
        Thread.Sleep(900);
        Assert.Equal(new[] { 50, 70 }, _settled);
    }

    [Fact]
    public void ComABarraNaMaoOValorFinalEsperaSoltar()
    {
        var s = New(100);
        s.Held = true;
        s.Post(40);
        Thread.Sleep(500);
        Assert.Equal(new[] { 40 }, _sent);                 // o ajuste ao vivo não espera
        Assert.Empty(_settled);
        s.Held = false;
        Thread.Sleep(500);
        Assert.Equal(new[] { 40 }, _settled);
    }

    [Fact]
    public void ErroNoEnvioNaoTravaOsProximos()
    {
        var s = New(100, v => { if (v == 1) throw new InvalidOperationException(); });
        s.Post(1);
        Thread.Sleep(50);
        s.Post(2);
        Thread.Sleep(300);
        Assert.Equal(new[] { 2 }, _sent);
        Assert.Equal(new[] { 2 }, _settled);
    }
}
