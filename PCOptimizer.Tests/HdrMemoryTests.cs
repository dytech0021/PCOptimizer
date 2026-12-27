using System;
using PCOptimizer.Services;
using Xunit;

namespace PCOptimizer.Tests;

/// <summary>Trava a regra que impede o app de desligar o HDR de quem usa HDR.</summary>
public sealed class HdrMemoryTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0);

    [Fact]
    public void TelaQueJaEstavaEmHdrContinuaSendoDeHdr()
    {
        var m = new HdrMemory();
        m.Choose([("MG900", true), ("RTK", false)]);
        Assert.True(m.UsesHdr("MG900", T0.AddHours(3)));
        Assert.True(m.UsesHdr("mg900", T0));              // o Windows muda a caixa do caminho
        Assert.False(m.UsesHdr("RTK", T0));
        Assert.False(m.UsesHdr("nunca vista", T0));
    }

    [Fact]
    public void HdrQueApagaNaTrocaDeTelasEVoltaAindaEDoUsuario()
    {
        var m = new HdrMemory();
        m.Choose([("MG900", true)]);
        m.See([("MG900", false)], T0);                    // o vídeo ainda está assentando
        Assert.True(m.UsesHdr("MG900", T0.AddSeconds(8)));
        m.See([("MG900", false)], T0.AddSeconds(50));     // continua apagado: o prazo não renova
        Assert.False(m.UsesHdr("MG900", T0.AddSeconds(70)));
    }

    [Fact]
    public void HdrDesligadoDePropositoQueLigaSozinhoNaoEDoUsuario()
    {
        var m = new HdrMemory();
        m.Choose([("MG900", true)]);
        m.Choose([("MG900", false)]);                     // "Corrigir cor agora"
        Assert.False(m.UsesHdr("MG900", T0));             // religou ao reconectar: pode desfazer
    }

    [Fact]
    public void TelaDesativadaVoltaComoEstava()
    {
        var m = new HdrMemory();
        m.Choose([("MG900", true), ("MG800", true)]);
        m.See([("MG900", true)], T0);                     // "Só esta": a MG800 saiu da lista
        Assert.True(m.UsesHdr("MG800", T0.AddDays(2)));
    }
}
