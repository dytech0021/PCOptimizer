// Abre o programa de verdade, arrasta as barras de brilho com o mouse e compara a
// posição do ponteiro com a do botão da barra NOS PIXELS DA TELA — não com o que
// o programa diz. Só roda na máquina de teste.
//   TesteBarra --exe app\PCOptimizer.exe --rotulo v1.2.3 --cenario X [--limite 200]
//     comum | ddc | hdr           arrasta as barras de brilho
//     umatela | umatela-autofix   o HDR sobrevive ao "Só esta" e ao Win+P? (UmaTela.cs)
//     botoes                      e aos botões de HDR e de acesso remoto?
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using PCOptimizer.Services;
using Screen = System.Windows.Forms.Screen;

static unsafe partial class Teste
{
    #region Win32
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr c);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte sc, uint f, UIntPtr e);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int t, uint f);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr h);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, uint u, out IntPtr bits, IntPtr s, uint o);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint op);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string dev, ref DEVMODE dm, IntPtr h, uint f, IntPtr p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string dev, int i, ref DEVMODE dm);
    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER { public uint Size; public int W, H; public ushort Planes, Bits; public uint Comp, SizeImg; public int Xp, Yp; public uint Used, Imp; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        public ushort Spec, Driver, Size, Extra; public uint Fields; public int X, Y; public uint Orient, Fixed;
        public short Color, Duplex, YRes, TT, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public ushort LogPix; public uint Bpp, W, H, Flags, Freq, a, b, c, d, e, f, g, i;
    }
    #endregion

    static readonly Stopwatch _rel = Stopwatch.StartNew();
    static double Agora => _rel.Elapsed.TotalMilliseconds;
    static readonly List<string> _falhas = new();
    static readonly List<string> _resumo = new();
    static void Diz(string s) { _resumo.Add(s); Console.WriteLine(s); }

    /// <summary>Uma linha fina da tela, logo acima do trilho: ali só o botão é claro.</summary>
    sealed class Faixa
    {
        readonly IntPtr _tela = GetDC(IntPtr.Zero), _mem;
        readonly uint* _px; readonly int _x, _y, _w;
        public Faixa(int x, int y, int w)
        {
            (_x, _y, _w) = (x, y, w);
            _mem = CreateCompatibleDC(_tela);
            var bi = new BITMAPINFOHEADER { Size = (uint)sizeof(BITMAPINFOHEADER), W = w, H = -1, Planes = 1, Bits = 32 };
            SelectObject(_mem, CreateDIBSection(_tela, ref bi, 0, out IntPtr bits, IntPtr.Zero, 0));
            _px = (uint*)bits;
        }
        /// <summary>Centro do botão em pixels da tela; NaN se não aparece.</summary>
        public double Centro()
        {
            BitBlt(_mem, 0, 0, _w, 1, _tela, _x, _y, 0x00CC0020);
            int n = 0; double soma = 0;
            for (int i = 0; i < _w; i++)
            {
                uint c = _px[i];
                if (((c >> 16) & 255) + ((c >> 8) & 255) + (c & 255) > 450) { n++; soma += i; }
            }
            return n is >= 5 and <= 40 ? _x + soma / n + 0.5 : double.NaN;
        }
    }

    sealed record Barra(string Nome, AutomationElement Slider, double X0, double Vao, int Y, Faixa Tela)
    {
        public double X(double pct) => X0 + Vao * pct / 100;
        public double Pct(double x) => (x - X0) / Vao * 100;
        public double Valor => ((RangeValuePattern)Slider.GetCurrentPattern(RangeValuePattern.Pattern)).Current.Value;
    }

    [STAThread]
    static int Main(string[] a)
    {
        string Arg(string n, string p = "") { int i = Array.IndexOf(a, "--" + n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : p; }
        string exe = Path.GetFullPath(Arg("exe", ".")), rotulo = Arg("rotulo", "app");
        string cenario = Arg("cenario", "?");
        bool botoes = cenario == "botoes", autofix = botoes || cenario == "umatela-autofix";
        bool umaTela = botoes || autofix || cenario == "umatela", hdr = umaTela || cenario == "hdr";
        double limite = double.Parse(Arg("limite", "200"));
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        timeBeginPeriod(1);
        if (a.Contains("--configuracoes")) return Configuracoes(Arg("cdb"));
        if (!hdr && cenario is not ("comum" or "ddc")) throw new ArgumentException("cenario desconhecido: " + cenario);
        Diz($"cenario {cenario}, programa {rotulo}");

        if (hdr) LigarHdr();
        if (umaTela) PrepararUmaTela(autofix);
        var p = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! })!;
        try
        {
            Thread.Sleep(9000);
            var janela = AcharJanela(p);
            for (int t = 0; janela == null && t < 3; t++) { Atalho(); Thread.Sleep(5000); janela = AcharJanela(p); }
            if (janela == null) throw new InvalidOperationException(p.HasExited ? $"o programa fechou ({p.ExitCode})" : "a janela de brilho nao abriu");
            Thread.Sleep(4000);

            // A janela vai para a tela em HDR (se houver): é lá que o desenho sofre.
            var telaHdr = HdrService.GetAllHdrInfo().FirstOrDefault(h => h.IsEnabled);
            var destino = telaHdr != null ? new Point(telaHdr.SourceX + 60, telaHdr.SourceY + 40) : new Point(60, 40);
            SetWindowPos(new IntPtr(janela.Current.NativeWindowHandle), IntPtr.Zero, destino.X, destino.Y, 0, 0, 0x1 | 0x4 | 0x10);
            Thread.Sleep(2500);

            if (botoes) TestarBotoes(janela, p);
            else if (umaTela) TestarUmaTela(janela, p, autofix);
            else foreach (var b in Barras(janela)) Testar(b, limite);
            Foto(rotulo + (hdr ? "-hdr" : ""));
        }
        catch (Exception ex) { _falhas.Add(ex.Message); Console.WriteLine(ex); Foto(rotulo + "-erro"); }
        finally { try { p.Kill(true); } catch { } }

        MostrarLog();
        string titulo = $"{rotulo} / {cenario}";
        Console.WriteLine($"::notice title={titulo}::{string.Join("%0A", _resumo)}");
        if (_falhas.Count == 0) { Console.WriteLine("PASSOU"); return 0; }
        Console.WriteLine($"::error title={titulo}::{string.Join("%0A", _falhas)}");
        return 1;
    }

    static void LigarHdr()
    {
        foreach (var s in Screen.AllScreens.Skip(1))    // o monitor virtual nasce em 800x600
        {
            var dm = new DEVMODE { Size = (ushort)Marshal.SizeOf<DEVMODE>(), Device = "", Form = "" };
            if (!EnumDisplaySettingsW(s.DeviceName, -1, ref dm)) continue;
            // Sem placa de vídeo, quem desenha a tela HDR é o processador: numa tela
            // menor o custo do desenho some e sobra o do programa.
            var modo = (Environment.GetEnvironmentVariable("HDR_MODO") is { Length: > 0 } hm ? hm : "1920x1080").Split('x');
            dm.W = uint.Parse(modo[0]); dm.H = uint.Parse(modo[1]); dm.Fields = 0x80000 | 0x100000;
            Console.WriteLine($"{s.DeviceName} {dm.W}x{dm.H}: {ChangeDisplaySettingsExW(s.DeviceName, ref dm, IntPtr.Zero, 1, IntPtr.Zero)}");
        }
        Thread.Sleep(3000);
        foreach (var h in HdrService.GetAllHdrInfo().Where(h => h.IsSupported && !h.IsEnabled))
            HdrService.SetHdrEnabledEx(h.AdapterIdLow, h.AdapterIdHigh, h.TargetId, true, out _);
        Thread.Sleep(4000);
        foreach (var h in HdrService.GetAllHdrInfo())
            Console.WriteLine($"'{h.FriendlyName}' em ({h.SourceX},{h.SourceY}) HDR={h.IsEnabled}");
        if (!HdrService.AnyHdrOn()) _falhas.Add("o HDR nao ligou");
    }

    static AutomationElement? AcharJanela(Process p)
    {
        foreach (AutomationElement w in AutomationElement.RootElement.FindAll(TreeScope.Children,
                     new PropertyCondition(AutomationElement.ProcessIdProperty, p.Id)))
            if (w.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "TxtPreset1Name")) != null)
                return w;
        return null;
    }

    static void Atalho()
    {
        foreach (byte k in new byte[] { 0x11, 0x10, 0x42 }) keybd_event(k, 0, 0, UIntPtr.Zero);
        foreach (byte k in new byte[] { 0x42, 0x10, 0x11 }) keybd_event(k, 0, 2, UIntPtr.Zero);
    }

    static List<Barra> Barras(AutomationElement janela)
    {
        var lista = new List<Barra>();
        string nome = ""; bool primeira = false;
        foreach (AutomationElement e in janela.FindAll(TreeScope.Descendants, new OrCondition(
                     new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                     new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Slider))))
        {
            if (e.Current.ControlType == ControlType.Edit)
            {
                nome = ((ValuePattern)e.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;
                primeira = true;
                continue;
            }
            if (!primeira || !e.Current.IsEnabled) continue;   // a segunda barra do monitor é o contraste
            primeira = false;
            var r = e.Current.BoundingRectangle;
            var botao = e.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Thumb));
            var rb = botao.Current.BoundingRectangle;
            int y = (int)Math.Round(rb.Y + rb.Height / 2);
            var faixa = new Faixa((int)r.X, y - (int)Math.Round(rb.Height / 3), (int)r.Width);
            var b = new Barra(nome, e, r.X + rb.Width / 2, r.Width - rb.Width, y, faixa);
            double visto = faixa.Centro(), dito = rb.X + rb.Width / 2;
            Console.WriteLine($"barra '{nome}': valor {b.Valor:N0}, botao em {dito:N1} (UIA) / {visto:N1} (tela)");
            if (double.IsNaN(visto) || Math.Abs(visto - dito) > 3) { _falhas.Add($"nao enxergo o botao de '{nome}' na tela"); continue; }
            lista.Add(b);
        }
        if (lista.Count == 0) _falhas.Add("nenhuma barra de brilho na janela");
        return lista;
    }

    // ── Arrastes ─────────────────────────────────────────────────────────
    static readonly List<(double T, double X)> _ponteiro = new(), _visto = new();
    static volatile bool _filmando;

    static void Testar(Barra b, double limite)
    {
        Diz($"== {b.Nome} (valor inicial {b.Valor:N0}%)");
        double x = b.Tela.Centro();
        var piores = new List<(string N, double Atraso, double Parado)>();

        void Arrasta(string nome, params (double Pct, double Ms)[] caminho) => ArrastaDe(nome, null, caminho);
        void ArrastaDe(string nome, double? pega, params (double Pct, double Ms)[] caminho)
        {
            var r = Arrastar(b, pega, caminho);
            piores.Add((nome, r.Atraso, r.Parado));
            Diz($"   {nome,-28} atraso max {r.Atraso,5:N0} ms (p95 {r.P95,4:N0}) | botao parado ate {r.Parado,5:N0} ms | " +
                $"{r.Fps,3:N0} posicoes/s | fim: ponteiro {r.FimPonteiro:N1}% tela {r.FimTela:N1}% valor {b.Valor:N1}%");
            if (double.IsNaN(r.FimTela) || Math.Abs(r.FimTela - r.FimPonteiro) > 1.5)
                _falhas.Add($"{b.Nome}/{nome}: a barra terminou em {r.FimTela:N1}% com o ponteiro em {r.FimPonteiro:N1}%");
        }

        Arrasta("devagar", (30, 300), (85, 1500));
        Arrasta("rapido", (15, 350));
        Arrasta("vai e volta segurando", (80, 250), (20, 250), (80, 250), (20, 250), (80, 250), (20, 250), (80, 250), (40, 250));
        for (int i = 1; i <= 8; i++) Arrasta($"arrasta e solta {i}", (i % 2 == 1 ? 75 : 25, 200));
        // Aperta na barra longe do botão, que tem de pular para lá e seguir o mouse.
        for (int i = 1; i <= 4; i++) ArrastaDe($"pega longe do botao {i}", i % 2 == 1 ? 80 : 20, (i % 2 == 1 ? 35 : 65, 300));
        Arrasta("tremendo", Enumerable.Range(0, 40).Select(i => (40.0 + i * 0.8 + (i % 2) * 3, 40.0)).ToArray());
        Thread.Sleep(800);

        double pior = piores.Max(p => p.Atraso), parado = piores.Max(p => p.Parado);
        Diz($"   PIOR: atraso {pior:N0} ms, botao parado {parado:N0} ms (limite {limite:N0})");
        if (Math.Max(pior, parado) > limite) _falhas.Add($"{b.Nome}: a barra ficou {Math.Max(pior, parado):N0} ms sem acompanhar o mouse");
        Conferir(b);
    }

    static (double Atraso, double P95, double Parado, double Fps, double FimPonteiro, double FimTela) Arrastar(Barra b, double? pega, (double Pct, double Ms)[] caminho)
    {
        double x = pega is { } longe ? Math.Round(b.X(longe)) : b.Tela.Centro();
        if (double.IsNaN(x)) x = b.X(b.Valor);
        SetCursorPos((int)Math.Round(x), b.Y); Thread.Sleep(60);
        _ponteiro.Clear(); _visto.Clear();
        _filmando = true;
        var camera = new Thread(() =>
        {
            while (_filmando) { double c = b.Tela.Centro(); _visto.Add((Agora, c)); Thread.Sleep(2); }
        }) { Priority = ThreadPriority.Highest };
        camera.Start();

        double de = x, inicio = Agora; int ultimo = int.MinValue;
        _ponteiro.Add((inicio, x));
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(30);
        foreach (var (pct, ms) in caminho)
        {
            double ate = b.X(pct), t0 = Agora, t;
            while ((t = Agora - t0) < ms)
            {
                int px = (int)Math.Round(de + (ate - de) * t / ms);
                if (px != ultimo) { SetCursorPos(px, b.Y); _ponteiro.Add((Agora, px)); ultimo = px; }
                Thread.Sleep(3);
            }
            de = ate;
        }
        int fim = (int)Math.Round(de); SetCursorPos(fim, b.Y); _ponteiro.Add((Agora, fim));
        double parou = Agora;
        Thread.Sleep(350);
        mouse_event(4, 0, 0, 0, UIntPtr.Zero);
        Thread.Sleep(80);
        _filmando = false; camera.Join();
        double tela = b.Tela.Centro();

        // Atraso: há quanto tempo o ponteiro passou por onde o botão está desenhado.
        var atrasos = new List<double>(); double parado = 0, desde = inicio, xAnt = double.NaN; int trocas = 0;
        foreach (var (t, xb) in _visto.ToArray())
        {
            if (t < inicio || double.IsNaN(xb)) continue;
            if (double.IsNaN(xAnt) || Math.Abs(xb - xAnt) > 0.6) { trocas++; xAnt = xb; desde = t; }
            double onde = Onde(t);
            if (Math.Abs(onde - xb) <= 2) { atrasos.Add(0); desde = t; continue; }
            parado = Math.Max(parado, t - desde);
            atrasos.Add(t - UltimaVezEm(xb, t, inicio));
        }
        atrasos.Sort();
        return (atrasos.Count > 0 ? atrasos[^1] : 9999, atrasos.Count > 0 ? atrasos[(int)(atrasos.Count * 0.95)] : 9999, parado,
                trocas / Math.Max(0.001, (parou - inicio) / 1000), b.Pct(fim), b.Pct(tela));
    }

    static double Onde(double t)
    {
        double x = _ponteiro[0].X;
        foreach (var (tp, xp) in _ponteiro) { if (tp > t) break; x = xp; }
        return x;
    }

    static double UltimaVezEm(double x, double t, double inicio)
    {
        for (int i = _ponteiro.Count - 1; i >= 1; i--)
        {
            var (t1, x1) = _ponteiro[i]; var (t0, x0) = _ponteiro[i - 1];
            if (t0 > t) continue;
            if (x >= Math.Min(x0, x1) - 1.5 && x <= Math.Max(x0, x1) + 1.5) return Math.Min(t1, t);
        }
        return inicio;
    }

    /// <summary>O brilho aplicado tem de ser o da barra.</summary>
    static void Conferir(Barra b)
    {
        int quer = (int)Math.Round(b.Valor);
        var h = HdrService.GetAllHdrInfo().FirstOrDefault(i => i.IsEnabled && i.FriendlyName.Length > 0 && b.Nome.Contains(i.FriendlyName));
        if (h != null)
        {
            int tem = HdrService.GetSdrBrightness(h.AdapterIdLow, h.AdapterIdHigh, h.TargetId);
            Diz($"   brilho do Windows (HDR): {tem}% — barra {quer}%");
            if (Math.Abs(tem - quer) > 1) _falhas.Add($"{b.Nome}: brilho {tem}% com a barra em {quer}%");
        }
        string log = Environment.GetEnvironmentVariable("DDC_LOG") ?? "";
        if (h == null && File.Exists(log))
        {
            string[] l = File.ReadAllLines(log).Where(s => s.Contains("brilho")).ToArray();
            if (l.Length == 0) return;
            Diz($"   monitor simulado: {l.Length} envio(s), ultimo '{l[^1]}' — barra {quer}%");
            if (!l[^1].EndsWith($"={quer}")) _falhas.Add($"{b.Nome}: o monitor ficou em '{l[^1]}' com a barra em {quer}%");
            File.WriteAllText(log, "");
        }
    }

    static void Foto(string nome)
    {
        try
        {
            var r = Screen.AllScreens.Select(s => s.Bounds).Aggregate(Rectangle.Union);
            using var bmp = new Bitmap(r.Width, r.Height);
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
            bmp.Save($"tela-{nome}.png");
        }
        catch (Exception ex) { Console.WriteLine("foto: " + ex.Message); }
    }

    static void MostrarLog()
    {
        string pasta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCOptimizer", "logs");
        if (!Directory.Exists(pasta)) return;
        foreach (string f in Directory.GetFiles(pasta))
            foreach (string l in File.ReadLines(f).Where(l => l.Contains("Brilho") || l.Contains("Monitores:") || l.Contains("HDR") || l.Contains("AutoFix") || l.Contains("Vigia") || l.Contains("ERRO") || l.Contains("ERROR") || l.Contains("WARN")).TakeLast(30))
                Console.WriteLine("log: " + l);
    }
}
