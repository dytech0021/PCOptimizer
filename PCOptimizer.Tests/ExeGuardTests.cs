using System;
using System.IO;
using PCOptimizer.Services;
using Xunit;

namespace PCOptimizer.Tests;

public sealed class ExeGuardTests
{
    [Fact]
    public void ReconhecePartesDoProgramaQueFaltam()
    {
        Assert.True(ExeGuard.IsMissingProgramPart(new FileNotFoundException()));
        Assert.True(ExeGuard.IsMissingProgramPart(
            new FileNotFoundException("x", "System.Drawing.Common, Version=10.0.0.0, Culture=neutral")));
        Assert.True(ExeGuard.IsMissingProgramPart(new DllNotFoundException()));
        Assert.True(ExeGuard.IsMissingProgramPart(new BadImageFormatException()));
    }

    [Fact]
    public void ArquivoComumQueNaoExisteNaoConta()
    {
        Assert.False(ExeGuard.IsMissingProgramPart(new FileNotFoundException("x", @"C:\pasta\foto.png")));
        Assert.False(ExeGuard.IsMissingProgramPart(new InvalidOperationException()));
    }
}
