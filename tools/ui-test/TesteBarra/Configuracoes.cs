// --configuracoes: como o PRÓPRIO Windows muda o brilho do HDR durante o arraste?
// Abre as Configurações, prende um depurador nelas e arrasta o controle
// "SDR content brightness", anotando cada chamada feita ao sistema.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using PCOptimizer.Services;

static unsafe partial class Teste
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibraryW(string n);
    [DllImport("kernel32.dll")] static extern IntPtr GetProcAddress(IntPtr h, IntPtr ordinal);

    static string Nome(AutomationElement e) { try { return e.Current.Name; } catch { return ""; } }

    static AutomationElement? Achar(AutomationElement onde, ControlType tipo, params string[] pedacos) =>
        onde.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, tipo))
            .Cast<AutomationElement>().FirstOrDefault(e => pedacos.Any(p => Nome(e).Contains(p, StringComparison.OrdinalIgnoreCase)));

    static void Listar(AutomationElement onde)
    {
        foreach (AutomationElement e in onde.FindAll(TreeScope.Descendants, Condition.TrueCondition))
            try
            {
                string n = e.Current.Name;
                if (n.Length > 0) Console.WriteLine($"      {e.Current.ControlType.ProgrammaticName.Replace("ControlType.", "")} '{(n.Length > 90 ? n[..90] : n)}' {e.Current.BoundingRectangle}");
            }
            catch { }
    }

    static int Configuracoes(string cdb)
    {
        LigarHdr();
        PrepararUmaTela(false);
        Process.Start(new ProcessStartInfo("ms-settings:display") { UseShellExecute = true });
        Thread.Sleep(9000);
        Foto("config-tela");
        AutomationElement? Janela() => AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition)
            .Cast<AutomationElement>().FirstOrDefault(e => Nome(e) is "Settings" or "Configurações");
        var j = Janela();
        if (j == null) { Console.WriteLine("as Configuracoes nao abriram"); return 2; }
        try { ((WindowPattern)j.GetCurrentPattern(WindowPattern.Pattern)).SetWindowVisualState(WindowVisualState.Maximized); } catch (Exception ex) { Console.WriteLine(ex.Message); }
        Thread.Sleep(2500);
        var barra = Achar(j, ControlType.Slider, "SDR", "content brightness", "Brightness balance");
        if (barra == null)
        {
            // A barra mora na página "HDR".
            var hdr = new[] { ControlType.Button, ControlType.ListItem, ControlType.Group, ControlType.Hyperlink }
                .Select(t => Achar(j, t, "HDR")).FirstOrDefault(e => e != null);
            Console.WriteLine("abrindo: " + (hdr == null ? "(nada com HDR)" : Nome(hdr)));
            if (hdr != null)
            {
                try { ((InvokePattern)hdr.GetCurrentPattern(InvokePattern.Pattern)).Invoke(); }
                catch { ClicarComMouse(hdr); }
                Thread.Sleep(5000);
            }
            // A página abre num monitor qualquer: escolhe na lista o que está em HDR.
            var lista = Achar(Janela()!, ControlType.ComboBox, "display");
            if (lista != null)
            {
                ((ExpandCollapsePattern)lista.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
                Thread.Sleep(1500);
                var item = AutomationElement.RootElement.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem))
                    .Cast<AutomationElement>().FirstOrDefault(e => Nome(e).Contains("VDD"));
                Console.WriteLine("monitor na lista: " + (item == null ? "(nao achei)" : Nome(item)));
                if (item != null) ((SelectionItemPattern)item.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
                Thread.Sleep(500);
                try { ((ExpandCollapsePattern)lista.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse(); } catch { }
                Thread.Sleep(3000);
            }
            barra = Janela()!.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Slider))
                .Cast<AutomationElement>().FirstOrDefault(e => Nome(e) != "Seek");
        }
        Foto("config-hdr");
        Listar(Janela()!);
        if (barra == null) { Console.WriteLine("nao achei a barra de brilho do HDR"); return 2; }
        Console.WriteLine($"barra: '{Nome(barra)}' {barra.Current.BoundingRectangle}");

        // Depurador preso às Configurações: toda chamada vira uma linha com a hora.
        IntPtr dwm = LoadLibraryW("dwmapi.dll");
        long rva = GetProcAddress(dwm, new IntPtr(171)).ToInt64() - dwm.ToInt64();
        var alvo = Process.GetProcessesByName("SystemSettings").First();
        string log = Path.GetFullPath("cdb.txt");
        string comandos = $".echo PRONTO; bp dwmapi+0x{rva:x} \".echotime; .echo IMAGEM-AO-VIVO; r xmm1; gc\"; " +
                          "bp user32!DisplayConfigSetDeviceInfo \".echotime; .echo GRAVACAO; dd @rcx L7; gc\"; bl; g";
        var dbg = Process.Start(new ProcessStartInfo(cdb) { UseShellExecute = false, ArgumentList = { "-pd", "-p", alvo.Id.ToString(), "-logo", log, "-c", comandos } })!;
        Thread.Sleep(12000);

        var r = barra.Current.BoundingRectangle;
        int y = (int)(r.Y + r.Height / 2);
        double x0 = r.X + r.Width * 0.30, x1 = r.X + r.Width * 0.80;
        var tela = HdrService.GetAllHdrInfo().First(h => h.IsEnabled);
        int Lido() => HdrService.GetSdrBrightness(tela.AdapterIdLow, tela.AdapterIdHigh, tela.TargetId);
        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} antes: API le {Lido()}%");
        SetCursorPos((int)x0, y); Thread.Sleep(300);
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(300);
        for (int i = 1; i <= 40; i++) { SetCursorPos((int)(x0 + (x1 - x0) * i / 40), y); Thread.Sleep(50); if (i % 10 == 0) Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} arrastando: API le {Lido()}%"); }
        Thread.Sleep(1500);
        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} parado, ainda segurando: API le {Lido()}%");
        mouse_event(4, 0, 0, 0, UIntPtr.Zero);
        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} SOLTOU");
        Thread.Sleep(2500);
        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} depois: API le {Lido()}%");
        Foto("config-fim");
        dbg.Kill();
        Thread.Sleep(1000);
        Console.WriteLine("── chamadas das Configuracoes ──");
        foreach (var l in File.ReadLines(log).Where(l => l.Length > 0)) Console.WriteLine("cdb: " + l);
        return 0;
    }
}
