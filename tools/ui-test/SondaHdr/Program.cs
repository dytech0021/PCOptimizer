// Sonda: mede o que cada forma de mudar o "brilho do conteúdo SDR" (HDR ligado)
// faz com o desenho da tela. Só roda na máquina de teste, com monitor virtual.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using PCOptimizer.Services;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

static class Sonda
{
    [StructLayout(LayoutKind.Sequential)]
    struct Pacote
    {
        public int Tipo; public uint Tamanho; public uint AdLow; public int AdHigh; public uint Id;
        public uint Nivel; public byte Final;
    }
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref Pacote p);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p, uint f);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr c);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("dwmapi.dll", EntryPoint = "#171")] static extern int DwmpSDRToHDRBoost(IntPtr monitor, double boost);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint p);

    static HdrInfo _tela = null!;
    static IntPtr _mon;

    static int Gravar(double pct, byte final)
    {
        var p = new Pacote
        {
            Tipo = unchecked((int)0xFFFFFFEE), Tamanho = (uint)Marshal.SizeOf<Pacote>(),
            AdLow = _tela.AdapterIdLow, AdHigh = _tela.AdapterIdHigh, Id = _tela.TargetId,
            Nivel = (uint)Math.Round(1000 + pct * 50), Final = final
        };
        return DisplayConfigSetDeviceInfo(ref p);
    }
    static int Boost(double pct) => DwmpSDRToHDRBoost(_mon, 1 + pct * 0.05);
    static int Lido() => HdrService.GetSdrBrightness(_tela.AdapterIdLow, _tela.AdapterIdHigh, _tela.TargetId);

    [STAThread]
    static int Main()
    {
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        timeBeginPeriod(1);
        Console.WriteLine("Windows " + Environment.OSVersion.Version);
        Listar("antes");
        foreach (var h in HdrService.GetAllHdrInfo().Where(h => h.IsSupported && !h.IsEnabled))
        {
            bool ok = HdrService.SetHdrEnabledEx(h.AdapterIdLow, h.AdapterIdHigh, h.TargetId, true, out string d);
            Console.WriteLine($"ligar HDR em '{h.FriendlyName}': {ok} ({d})");
        }
        Thread.Sleep(4000);
        Listar("depois");
        var ligado = HdrService.GetAllHdrInfo().FirstOrDefault(h => h.IsEnabled);
        if (ligado == null) { Console.WriteLine("RESULTADO: sem HDR nesta maquina"); return 2; }
        _tela = ligado;
        _mon = MonitorFromPoint(new Point(_tela.SourceX + 5, _tela.SourceY + 5), 2);

        // Janela branca (é nela que se lê o brilho) com um canto piscando, para o
        // compositor ter sempre o que desenhar.
        var form = new Form
        {
            FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, TopMost = true,
            Bounds = new Rectangle(_tela.SourceX + 200, _tela.SourceY + 200, 400, 400), BackColor = Color.White
        };
        var pisca = new Panel { Bounds = new Rectangle(0, 0, 40, 40), BackColor = Color.Black };
        form.Controls.Add(pisca);
        var timer = new System.Windows.Forms.Timer { Interval = 10 };
        timer.Tick += (_, _) => pisca.BackColor = pisca.BackColor == Color.Black ? Color.Gray : Color.Black;
        form.Shown += (_, _) =>
        {
            timer.Start();
            new Thread(() =>
            {
                try { Medir(); } catch (Exception ex) { Console.WriteLine("ERRO " + ex); }
                form.BeginInvoke(form.Close);
            }) { IsBackground = true }.Start();
        };
        Application.Run(form);
        return 0;
    }

    static void Listar(string quando)
    {
        foreach (var h in HdrService.GetAllHdrInfo())
            Console.WriteLine($"[{quando}] '{h.FriendlyName}' em ({h.SourceX},{h.SourceY}) HDR suportado={h.IsSupported} " +
                              $"ligado={h.IsEnabled} modo={h.ActiveColorMode} brilhoSDR={HdrService.GetSdrBrightness(h.AdapterIdLow, h.AdapterIdHigh, h.TargetId)}%");
    }

    // ── Captura ──────────────────────────────────────────────────────────
    static readonly List<(double T, float V)> _quadros = new();
    static readonly List<double> _flush = new();
    static readonly Stopwatch _rel = Stopwatch.StartNew();
    static volatile bool _parar;

    static void Capturar()
    {
        while (!_parar)
        {
            try { CapturarAteCair(); }
            catch (Exception ex) { Console.WriteLine("captura caiu: " + ex.Message.Trim()); Thread.Sleep(200); }
        }
    }

    static void CapturarAteCair()
    {
        using var fab = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        for (uint a = 0; fab.EnumAdapters1(a, out IDXGIAdapter1 ad).Success; a++)
            for (uint o = 0; ad.EnumOutputs(o, out IDXGIOutput saida).Success; o++)
            {
                if (saida.Description.Monitor != _mon) continue;
                Console.WriteLine($"placa: {ad.Description1.Description}");
                D3D11.D3D11CreateDevice(ad, DriverType.Unknown, DeviceCreationFlags.BgraSupport,
                    new[] { FeatureLevel.Level_11_0 }, out ID3D11Device? dev).CheckError();
                using var s5 = saida.QueryInterface<IDXGIOutput5>();
                using var dup = s5.DuplicateOutput1(dev!, new[] { Format.R16G16B16A16_Float });
                using var copia = dev!.CreateTexture2D(new Texture2DDescription
                {
                    Width = 1, Height = 1, MipLevels = 1, ArraySize = 1, Format = Format.R16G16B16A16_Float,
                    SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Staging,
                    CPUAccessFlags = CpuAccessFlags.Read
                });
                while (!_parar)
                {
                    var r = dup.AcquireNextFrame(200, out OutduplFrameInfo info, out IDXGIResource res);
                    if (r.Failure)
                    {
                        if (r.Code == unchecked((int)0x887A0027)) continue;   // sem quadro novo
                        r.CheckError();
                    }
                    double t = _rel.Elapsed.TotalMilliseconds;
                    using (var tex = res.QueryInterface<ID3D11Texture2D>())
                        dev.ImmediateContext.CopySubresourceRegion(copia, 0, 0, 0, 0, tex, 0,
                            new Vortice.Mathematics.Box(500, 500, 0, 501, 501, 1));
                    var map = dev.ImmediateContext.Map(copia, 0, MapMode.Read);
                    float v = (float)BitConverter.Int16BitsToHalf(Marshal.ReadInt16(map.DataPointer));
                    dev.ImmediateContext.Unmap(copia, 0);
                    res.Dispose();
                    dup.ReleaseFrame();
                    if (info.LastPresentTime != 0) lock (_quadros) _quadros.Add((t, v));
                }
                return;
            }
        throw new InvalidOperationException("saida do monitor nao encontrada");
    }

    static void Medir()
    {
        Thread.Sleep(1500);
        new Thread(Capturar) { IsBackground = true }.Start();
        new Thread(() =>
        {
            while (!_parar)
            {
                double t = _rel.Elapsed.TotalMilliseconds;
                DwmFlush();
                double d = _rel.Elapsed.TotalMilliseconds - t;
                lock (_flush) _flush.Add(d);
                if (d < 1) Thread.Sleep(5);
            }
        }) { IsBackground = true }.Start();
        Thread.Sleep(1500);

        Rodada("parado (referencia)", _ => 0);
        Rodada("final=1 (como esta hoje)", p => Gravar(p, 1));
        Rodada("final=0", p => Gravar(p, 0));
        Rodada("boost", Boost);
        Rodada("boost + final=0", p => Boost(p) | Gravar(p, 0));

        // Depois de parar: um final=1 só. E uma troca grande, para ver a pausa isolada.
        foreach (byte f in new byte[] { 1, 0 })
        {
            Gravar(20, 1); Thread.Sleep(1200); Limpar();
            var c = Stopwatch.StartNew(); int rc = Gravar(80, f); double ms = c.Elapsed.TotalMilliseconds;
            Thread.Sleep(1200);
            Resumo($"uma gravacao final={f}", new List<double> { ms }, rc, 80);
        }
        // O boost dura? E o valor gravado com final=0 continua depois?
        Gravar(20, 1); Thread.Sleep(1000); Boost(80); Limpar(); Thread.Sleep(3000);
        Resumo("boost 80 e esperar 3 s", new List<double> { 0 }, 0, 80);
        _parar = true;
        Thread.Sleep(400);
    }

    static void Limpar() { lock (_quadros) _quadros.Clear(); lock (_flush) _flush.Clear(); }

    static void Rodada(string nome, Func<double, int> envia)
    {
        Gravar(20, 1); Thread.Sleep(1200); Limpar();
        var tempos = new List<double>(); int rc = 0;
        for (int i = 1; i <= 60; i++)      // ~2 s de arraste de 20% a 80%
        {
            var c = Stopwatch.StartNew();
            rc |= envia(20 + i);
            tempos.Add(c.Elapsed.TotalMilliseconds);
            Thread.Sleep(16);
        }
        lock (_quadros) if (_quadros.Count > 0) Console.WriteLine($"   ao fim do arraste: branco={_quadros[^1].V:N2}");
        Thread.Sleep(800);
        Resumo(nome, tempos, rc, 80);
    }

    static void Resumo(string nome, List<double> tempos, int rc, int alvo)
    {
        (double T, float V)[] q; double[] f;
        lock (_quadros) q = _quadros.ToArray();
        lock (_flush) f = _flush.ToArray();
        double maior = 0; int acima100 = 0;
        for (int i = 1; i < q.Length; i++)
        {
            double g = q[i].T - q[i - 1].T;
            maior = Math.Max(maior, g);
            if (g > 100) acima100++;
        }
        Console.WriteLine($"RESULTADO {nome}: rc=0x{rc:X} chamada media {tempos.Average():N1} ms pior {tempos.Max():N1} ms | " +
            $"quadros {q.Length}, maior buraco {maior:N0} ms, buracos>100ms {acima100} | DwmFlush pior {(f.Length > 0 ? f.Max() : 0):N0} ms | " +
            $"branco {(q.Length > 0 ? q[0].V : 0):N2} -> {(q.Length > 0 ? q[^1].V : 0):N2} (esperado {1 + alvo * 0.05:N2}) | API le {Lido()}%");
    }
}
