using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using PCOptimizer.Services;
using Xunit;

namespace PCOptimizer.Tests;

/// <summary>Trava o que faz o brilho terminar onde a barra está.</summary>
public sealed class LatestValueSenderTests
{
    [Fact]
    public void MonitorLentoPulaOsIntermediariosETerminaNoUltimo()
    {
        var sent = new ConcurrentQueue<int>();
        var s = new LatestValueSender("t", v => { Thread.Sleep(30); sent.Enqueue(v); return true; });
        for (int i = 1; i <= 100; i++) { s.Post(i); Thread.Sleep(2); }
        Thread.Sleep(150);
        Assert.Equal(100, sent.Last());
        Assert.InRange(sent.Count, 3, 30);
        Assert.Equal(sent.OrderBy(v => v), sent);          // nunca volta para um valor antigo
    }

    [Fact]
    public void ReenviaOValorFinalParaConfirmar()
    {
        var sent = new ConcurrentQueue<int>();
        var s = new LatestValueSender("t", v => { sent.Enqueue(v); return true; }, confirmAfterMs: 160);
        s.Post(40);
        Thread.Sleep(500);
        Assert.Equal(new[] { 40, 40 }, sent);
        s.Post(70);                                        // e volta a funcionar depois de parar
        Thread.Sleep(500);
        Assert.Equal(new[] { 40, 40, 70, 70 }, sent);
    }

    [Fact]
    public void ErroNoEnvioNaoTravaOsProximos()
    {
        var sent = new ConcurrentQueue<int>();
        var s = new LatestValueSender("t", v =>
        {
            if (v == 1) throw new System.InvalidOperationException();
            sent.Enqueue(v);
            return true;
        });
        s.Post(1);
        Thread.Sleep(50);
        s.Post(2);
        Thread.Sleep(100);
        Assert.Equal(new[] { 2 }, sent);
    }
}
