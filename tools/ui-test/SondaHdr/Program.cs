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
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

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

    // Captura do próprio Windows, em HDR: branco SDR = nível/1000 (1,00 = 80 nits).
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IItemInterop { IntPtr CreateForWindow(IntPtr w, ref Guid iid); IntPtr CreateForMonitor(IntPtr m, ref Guid iid); }
    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAcesso { IntPtr GetInterface(ref Guid iid); }
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr dev);

    static ID3D11Device _dev = null!;
    static ID3D11Texture2D _copia = null!;
    static Direct3D11CaptureFramePool _pool = null!;
    static GraphicsCaptureSession _sessao = null!;

    static void ComecarCaptura()
    {
        using var fab = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        fab.EnumAdapters1(0, out IDXGIAdapter1 ad).CheckError();
        Console.WriteLine("placa: " + ad.Description1.Description);
        D3D11.D3D11CreateDevice(ad, DriverType.Unknown, DeviceCreationFlags.BgraSupport,
            new[] { FeatureLevel.Level_11_0 }, out ID3D11Device? dev).CheckError();
        _dev = dev!;
        using (var mt = _dev.QueryInterface<ID3D11Multithread>()) mt.SetMultithreadProtected(true);
        _copia = _dev.CreateTexture2D(new Texture2DDescription
        {
            Width = 1, Height = 1, MipLevels = 1, ArraySize = 1, Format = Format.R16G16B16A16_Float,
            SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read
        });
        using var dxgi = _dev.QueryInterface<IDXGIDevice>();
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out IntPtr abi));
        var rt = MarshalInspectable<IDirect3DDevice>.FromAbi(abi);
        var iid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        var item = GraphicsCaptureItem.FromAbi(GraphicsCaptureItem.As<IItemInterop>().CreateForMonitor(_mon, ref iid));
        Console.WriteLine($"captura: '{item.DisplayName}' {item.Size.Width}x{item.Size.Height}");
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(rt, DirectXPixelFormat.R16G16B16A16Float, 2, item.Size);
        _pool.FrameArrived += (p, _) =>
        {
            using var q = p.TryGetNextFrame();
            if (q == null) return;
            var idTex = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            using var tex = new ID3D11Texture2D(q.Surface.As<IAcesso>().GetInterface(ref idTex));
            _dev.ImmediateContext.CopySubresourceRegion(_copia, 0, 0, 0, 0, tex, 0, new Vortice.Mathematics.Box(400, 400, 0, 401, 401, 1));
            var map = _dev.ImmediateContext.Map(_copia, 0, MapMode.Read);
            float v = (float)BitConverter.Int16BitsToHalf(Marshal.ReadInt16(map.DataPointer));
            _dev.ImmediateContext.Unmap(_copia, 0);
            lock (_quadros) _quadros.Add((q.SystemRelativeTime.TotalMilliseconds, v));
        };
        _sessao = _pool.CreateCaptureSession(item);
        _sessao.StartCapture();
    }

    /// <summary>O que está guardado no registro do Windows (vale depois de reiniciar).</summary>
    static string Registro()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\MonitorDataStore");
            if (k == null) return "sem chave";
            return string.Join(" ", k.GetSubKeyNames().Select(n =>
            {
                using var m = k.OpenSubKey(n);
                return $"{n}:{{{string.Join(",", m!.GetValueNames().Select(v => $"{v}={m.GetValue(v)}"))}}}";
            }));
        }
        catch (Exception ex) { return ex.Message; }
    }

    static void Medir()
    {
        Thread.Sleep(1500);
        ComecarCaptura();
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
            Console.WriteLine($"   registro depois de final={f}: {Registro()}");
        }
        // O boost dura? E o valor gravado com final=0 continua depois?
        Gravar(20, 1); Thread.Sleep(1000); Boost(80); Limpar(); Thread.Sleep(3000);
        Resumo("boost 80 e esperar 3 s", new List<double> { 0 }, 0, 80);
        // final=0 e nada mais: a imagem fica ou volta? E um final=1 com o mesmo valor, depois?
        Gravar(20, 1); Thread.Sleep(1000); Gravar(60, 0); Limpar(); Thread.Sleep(3000);
        Resumo("final=0 em 60 e esperar 3 s", new List<double> { 0 }, 0, 60);
        Gravar(20, 1); Thread.Sleep(1000); Boost(60); Gravar(60, 0); Thread.Sleep(1000); Limpar();
        var c2 = Stopwatch.StartNew(); int rc2 = Gravar(60, 1); double ms2 = c2.Elapsed.TotalMilliseconds; Thread.Sleep(1200);
        Resumo("boost+0 e depois final=1 com o mesmo valor", new List<double> { ms2 }, rc2, 60);
        Console.WriteLine($"   registro no fim: {Registro()}");
        _parar = true;
        _sessao.Dispose(); _pool.Dispose();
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
