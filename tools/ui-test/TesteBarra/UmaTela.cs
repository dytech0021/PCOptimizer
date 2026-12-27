// "Só esta": o HDR do monitor principal tem de continuar ligado ao ficar com uma
// tela só, ao voltar com todas e ao usar o Win+P.
using System;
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
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string? dev, IntPtr dm, IntPtr h, uint f, IntPtr p);

    /// <summary>Como no PC do usuário: a tela em HDR é a principal.</summary>
    static void PrepararUmaTela(bool autofix)
    {
        var h = HdrService.GetAllHdrInfo().FirstOrDefault(i => i.IsEnabled);
        if (h == null) return;
        var telas = Screen.AllScreens;
        var hdr = telas.First(s => s.Bounds.X == h.SourceX && s.Bounds.Y == h.SourceY);
        int x = hdr.Bounds.Width;
        Posicionar(hdr.DeviceName, 0, 0, 0x10);
        foreach (var s in telas.Where(s => s.DeviceName != hdr.DeviceName)) { Posicionar(s.DeviceName, x, 0, 0); x += s.Bounds.Width; }
        ChangeDisplaySettingsExW(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
        Thread.Sleep(4000);
        Console.WriteLine("depois de virar principal: " + Estado());
        foreach (var i in HdrService.GetAllHdrInfo().Where(i => i.IsSupported && !i.IsEnabled))
            HdrService.SetHdrEnabledEx(i.AdapterIdLow, i.AdapterIdHigh, i.TargetId, true, out _);
        Thread.Sleep(4000);
        Console.WriteLine("antes de abrir o programa: " + Estado());

        string pasta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCOptimizer");
        Directory.CreateDirectory(pasta);
        File.WriteAllText(Path.Combine(pasta, "settings.json"), $"{{\"AutoFixColorOnDisplayChange\":{(autofix ? "true" : "false")}}}");
    }

    static void Posicionar(string dev, int x, int y, uint extra)
    {
        var dm = new DEVMODE { Size = (ushort)Marshal.SizeOf<DEVMODE>(), Device = "", Form = "" };
        EnumDisplaySettingsW(dev, -1, ref dm);
        dm.X = x; dm.Y = y; dm.Fields = 0x20;
        ChangeDisplaySettingsExW(dev, ref dm, IntPtr.Zero, 1 | 0x10000000 | extra, IntPtr.Zero);
    }

    static string Estado() => string.Join(" + ", HdrService.GetAllHdrInfo()
        .Select(h => $"{h.FriendlyName} {(h.IsEnabled ? "HDR" : h.WcgEnabled ? "WCG" : "SDR")} em ({h.SourceX},{h.SourceY})"));

    static bool HdrVivo() => HdrService.AnyHdrOn();

    /// <summary>Acompanha o HDR por um tempo e anota cada mudança.</summary>
    static void Vigiar(string passo, int segundos)
    {
        string antes = ""; double t0 = Agora;
        while (Agora - t0 < segundos * 1000)
        {
            string e = Estado();
            if (e != antes) Diz($"   [{passo} +{(Agora - t0) / 1000,4:N1} s] {e}");
            antes = e;
            Thread.Sleep(100);
        }
        if (!HdrVivo()) _falhas.Add($"{passo}: o HDR ficou desligado");
    }

    static AutomationElement? Botao(AutomationElement onde, string nome) => onde.FindFirst(TreeScope.Descendants, new AndCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
        new PropertyCondition(AutomationElement.NameProperty, nome)));

    static void Clicar(AutomationElement e) => ((InvokePattern)e.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    static void ClicarComMouse(AutomationElement e)
    {
        var r = e.Current.BoundingRectangle;
        SetCursorPos((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2)); Thread.Sleep(80);
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(40); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
    }

    static void HdrPorFora(bool ligar)
    {
        var h = HdrService.GetAllHdrInfo().FirstOrDefault(i => i.IsSupported);
        if (h != null) HdrService.SetHdrEnabledEx(h.AdapterIdLow, h.AdapterIdHigh, h.TargetId, ligar, out _);
    }

    static AutomationElement? PorId(AutomationElement onde, string id) =>
        onde.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));

    static AutomationElement? JanelaDoPrograma(Process p, string nome) => AutomationElement.RootElement.FindFirst(TreeScope.Descendants,
        new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, p.Id), new PropertyCondition(AutomationElement.NameProperty, nome)));

    /// <summary>A pergunta do programa: a janela principal tem o mesmo título, a pergunta tem os botões.</summary>
    static AutomationElement? BotaoDaPergunta(Process p, string titulo, string botao)
    {
        foreach (AutomationElement j in AutomationElement.RootElement.FindAll(TreeScope.Descendants, new AndCondition(
                     new PropertyCondition(AutomationElement.ProcessIdProperty, p.Id),
                     new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window),
                     new PropertyCondition(AutomationElement.NameProperty, titulo))))
            if (Botao(j, botao) is { } b) return b;
        return null;
    }

    /// <summary>Botão pelo Id, já habilitado; abre "Modos de exibição" se for preciso.</summary>
    static AutomationElement BotaoRemoto(AutomationElement janela, string id)
    {
        AutomationElement? b = null;
        bool Pronto() => (b = PorId(janela, id)) != null && b.Current.IsEnabled;
        if (!Ate(Pronto, 3))
        {
            if (b == null) ClicarComMouse(janela.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.NameProperty, "Modos de exibição")));
            if (!Ate(Pronto, 12)) { Foto("sem-" + id); throw new InvalidOperationException($"sem o botao {id}"); }
        }
        return b!;
    }

    static bool Ate(Func<bool> pronto, int segundos)
    {
        for (double t0 = Agora; Agora - t0 < segundos * 1000; Thread.Sleep(100)) if (pronto()) return true;
        return false;
    }

    /// <summary>Com "Corrigir sozinho" ligado: cada botão que mexe nas telas ou no HDR.</summary>
    static void TestarBotoes(AutomationElement janela, Process p)
    {
        Diz("inicio: " + Estado());
        void Passo(string nome, bool certo) { Diz($"   {(certo ? "ok " : "NAO")} {nome} — {Estado()}"); if (!certo) _falhas.Add(nome); }
        void ClicarHdr(string de)
        {
            AutomationElement? b = null;
            Ate(() => (b = Botao(janela, de)) != null && b.Current.IsEnabled, 12);
            if (b == null) { _falhas.Add($"nao achei o botao '{de}'"); return; }
            Clicar(b);
        }

        // 1. Botão de HDR: desligar e ligar de novo.
        ClicarHdr("HDR: Ligado");
        Passo("botao de HDR desliga", Ate(() => !HdrVivo(), 10));
        Thread.Sleep(2500);
        ClicarHdr("HDR: Desligado");
        Passo("botao de HDR liga", Ate(HdrVivo, 10));
        Vigiar("depois de ligar no botao", 9);

        // 2. Modo Acesso Remoto, respondendo "Sim".
        Clicar(BotaoRemoto(janela, "BtnRemoteMode"));
        AutomationElement? sim = null;
        if (!Ate(() => (sim = BotaoDaPergunta(p, "PC Optimizer", "Yes")) != null, 10)) { _falhas.Add("o modo remoto nao perguntou"); Foto("botoes-sem-pergunta"); return; }
        Clicar(sim!);
        Passo("modo remoto fica com uma tela", Ate(() => Screen.AllScreens.Length == 1, 10));
        Vigiar("modo remoto", 20);
        Clicar(BotaoRemoto(janela, "BtnRemoteMode"));
        Passo("sair do modo remoto traz as telas", Ate(() => Screen.AllScreens.Length > 1, 15));
        Vigiar("fora do modo remoto", 14);

        // 3. Calibrar → "Somente a tela principal", ida e volta.
        Clicar(BotaoRemoto(janela, "BtnRemoteTune"));
        AutomationElement? ajustes = null;
        Ate(() => (ajustes = JanelaDoPrograma(p, "Acesso Remoto — ajustes finos")) != null, 8);
        if (ajustes == null) { _falhas.Add("os ajustes finos nao abriram"); return; }
        Thread.Sleep(1500);
        Foto("ajustes-finos");
        ClicarComMouse(PorId(ajustes, "ChkSingle")!);
        Passo("ajuste fino fica com uma tela", Ate(() => Screen.AllScreens.Length == 1, 10));
        Vigiar("ajuste fino, uma tela", 9);
        Ate(() => PorId(ajustes, "ChkSingle") is { } c && c.Current.IsEnabled, 8);
        ClicarComMouse(PorId(ajustes, "ChkSingle")!);
        Passo("ajuste fino traz as telas", Ate(() => Screen.AllScreens.Length > 1, 10));
        Vigiar("ajuste fino, todas as telas", 9);
        Clicar(Botao(ajustes, "Fechar")!);
        Thread.Sleep(1500);

        // 4. O que a opção existe para fazer: HDR desligado que liga SOZINHO ao
        //    reconectar o acesso remoto tem de continuar sendo corrigido.
        ClicarHdr("HDR: Ligado");
        Passo("HDR desligado para o acesso remoto", Ate(() => !HdrVivo(), 10));
        Thread.Sleep(24000);
        HdrPorFora(true);
        Posicionar(Screen.PrimaryScreen!.DeviceName, 0, 0, 0);
        ChangeDisplaySettingsExW(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
        Passo("simulacao: o HDR ligou sozinho", Ate(HdrVivo, 5));
        Passo("a correcao automatica desligou o que ligou sozinho", Ate(() => !HdrVivo(), 12));
        Foto("botoes-fim");
    }

    static void TestarUmaTela(AutomationElement janela, Process p, bool autofix)
    {
        Diz("inicio: " + Estado());
        ClicarComMouse(janela.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Modos de exibição")));
        Thread.Sleep(1500);

        // O "Só esta" da linha marcada como principal.
        bool naPrincipal = false; AutomationElement? so = null;
        foreach (AutomationElement e in janela.FindAll(TreeScope.Descendants, new OrCondition(
                     new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                     new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))))
        {
            string n = e.Current.Name;
            if (n.StartsWith("Ativa")) naPrincipal = n.Contains("principal");
            if (n == "Só esta" && naPrincipal) { so = e; break; }
        }
        if (so == null) { _falhas.Add("nao achei o botao 'Só esta' da tela principal"); Foto("umatela-sem-botao"); return; }

        Clicar(so);
        double t0 = Agora; bool manteve = false;
        string antes = "";
        while (Agora - t0 < 14000 && !manteve)
        {
            string e = Estado();
            if (e != antes) Diz($"   [so esta +{(Agora - t0) / 1000,4:N1} s] {e}");
            antes = e;
            var pergunta = AutomationElement.RootElement.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ProcessIdProperty, p.Id),
                new PropertyCondition(AutomationElement.NameProperty, "PC Optimizer — Telas")));
            if (pergunta != null && Botao(pergunta, "Manter") is { } manter) { Thread.Sleep(1000); Clicar(manter); manteve = true; }
            Thread.Sleep(100);
        }
        Diz($"   perguntou se mantem: {manteve} ({(Agora - t0) / 1000:N1} s depois do clique)");
        if (!autofix)
        {
            // Placa de vídeo que derruba o HDR segundos depois da troca de telas.
            Thread.Sleep(1200);
            HdrPorFora(false);
            Diz("   (simulado: a troca de telas derrubou o HDR) " + Estado());
        }
        Vigiar("uma tela", 26);
        Foto("umatela-so-esta");

        var todas = Botao(janela, "Reativar todas as telas");
        if (todas == null) _falhas.Add("nao achei 'Reativar todas as telas'");
        else { Clicar(todas); Vigiar("todas de volta", 15); }

        // Win+P → "Somente tela do computador", com o programa aberto.
        Thread.Sleep(8000);
        Process.Start(new ProcessStartInfo("DisplaySwitch.exe", "/internal") { UseShellExecute = true });
        Vigiar("Win+P uma tela", 14);
        Process.Start(new ProcessStartInfo("DisplaySwitch.exe", "/extend") { UseShellExecute = true });
        Vigiar("Win+P estender", 14);
    }
}
