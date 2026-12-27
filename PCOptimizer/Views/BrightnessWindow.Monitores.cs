using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PCOptimizer.Services;

namespace PCOptimizer.Views
{
    // Parte da janela de brilho: uma linha de controles por monitor (brilho, contraste e botões).
    public partial class BrightnessWindow
    {
        private void BuildMonitorPanels(List<MonitorEntry> entries)
        {
            PnlMonitors.Children.Clear();
            _monitorControls.Clear();

            for (int i = 0; i < entries.Count; i++)
                PnlMonitors.Children.Add(CreateMonitorRow(entries[i], i > 0));
        }

        private FrameworkElement CreateMonitorRow(MonitorEntry entry, bool addSeparator)
        {
            var container = new StackPanel();

            if (addSeparator)
            {
                var sep = new Border { Height = 1, Margin = new Thickness(0, 6, 0, 8) };
                sep.SetResourceReference(Border.BackgroundProperty, "BorderColor");
                container.Children.Add(sep);
            }

            // Monitor name — editable TextBox styled as label (double-click to rename)
            string displayName = SettingsService.Current.MonitorAliases.TryGetValue(entry.HardwareId, out var alias)
                ? alias : entry.Name;

            var nameEdit = new TextBox
            {
                Text = displayName,
                FontSize = 11, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                IsReadOnly = true,
                Cursor = Cursors.Arrow,
                Padding = new Thickness(1, 0, 1, 0),
                MaxWidth = 150,
                ToolTip = "Duplo clique para renomear"
            };
            nameEdit.SetResourceReference(TextBox.ForegroundProperty, "TextPrimary");

            string hwId = entry.HardwareId;
            string originalName = entry.Name;

            nameEdit.MouseDoubleClick += (_, _) =>
            {
                nameEdit.IsReadOnly = false;
                nameEdit.Cursor = Cursors.IBeam;
                nameEdit.SetResourceReference(TextBox.BorderBrushProperty, "BorderColor");
                nameEdit.BorderThickness = new Thickness(0, 0, 0, 1);
                nameEdit.SelectAll();
                nameEdit.Focus();
            };

            void CommitRename()
            {
                string newName = nameEdit.Text.Trim();
                if (string.IsNullOrEmpty(newName)) newName = originalName;
                nameEdit.Text = newName;
                nameEdit.IsReadOnly = true;
                nameEdit.Cursor = Cursors.Arrow;
                nameEdit.BorderThickness = new Thickness(0);
                if (!string.IsNullOrEmpty(hwId))
                {
                    SettingsService.Current.MonitorAliases[hwId] = newName;
                    SettingsService.Save();
                }
            }

            void CancelRename()
            {
                nameEdit.Text = SettingsService.Current.MonitorAliases.TryGetValue(hwId, out var a)
                    ? a : originalName;
                nameEdit.IsReadOnly = true;
                nameEdit.Cursor = Cursors.Arrow;
                nameEdit.BorderThickness = new Thickness(0);
            }

            nameEdit.LostFocus  += (_, _) => CommitRename();
            nameEdit.KeyDown    += (_, ke) =>
            {
                if (ke.Key == Key.Enter)  { CommitRename(); Keyboard.ClearFocus(); ke.Handled = true; }
                if (ke.Key == Key.Escape) { CancelRename(); Keyboard.ClearFocus(); ke.Handled = true; }
            };

            var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 5) };
            var nameIcon = new TextBlock { Text = "🖥", FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            nameRow.Children.Add(nameIcon);
            nameRow.Children.Add(nameEdit);
            container.Children.Add(nameRow);

            // Com HDR ativo, o monitor ignora brilho DDC/CI e gamma ramp — o controle
            // real é o "brilho do conteúdo SDR" do Windows. Lê o valor atual para o
            // slider partir do ponto certo.
            int hdrSdrPct = entry.HdrSdrBrightness;

            // Brightness slider
            var sliderB = new Slider
            {
                Minimum = 0, Maximum = 100,
                Value = hdrSdrPct >= 0 ? hdrSdrPct : entry.Brightness,
                VerticalAlignment = VerticalAlignment.Center,
                IsEnabled = entry.SupportsBrightness || hdrSdrPct >= 0
            };
            var txtB = new TextBlock
            {
                Text = $"{(hdrSdrPct >= 0 ? hdrSdrPct : entry.Brightness)}%",
                FontSize = 12, FontWeight = FontWeights.Bold, Width = 44, TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            txtB.SetResourceReference(TextBlock.ForegroundProperty, "ButtonPrimaryBg");
            container.Children.Add(MakeSliderRow("☀️", sliderB, txtB, new Thickness(0, 0, 0, 6)));

            if (entry.HdrEnabled)
            {
                var hdrNote = new TextBlock
                {
                    Text = "HDR ativo — o brilho ajusta o conteúdo SDR (o mesmo controle " +
                           "das Configurações do Windows; o monitor ignora o brilho comum em HDR)",
                    FontSize = 9, Opacity = 0.85, Margin = new Thickness(0, 0, 0, 4),
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x89, 0xB4, 0xFA))
                };
                container.Children.Add(hdrNote);
            }

            // Contrast slider (DDC/CI only) — não existe em WMI nem no modo software
            Slider? sliderC = null;
            TextBlock? txtC = null;

            if (!entry.IsWmi && !entry.IsSoftware)
            {
                sliderC = new Slider
                {
                    Minimum = 0, Maximum = 100,
                    Value = entry.SupportsContrast ? entry.Contrast : 50,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsEnabled = entry.SupportsContrast
                };
                txtC = new TextBlock
                {
                    Text = entry.SupportsContrast ? $"{entry.Contrast}%" : "N/A",
                    FontSize = 12, FontWeight = FontWeights.Bold, Width = 44, TextAlignment = TextAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                txtC.SetResourceReference(TextBlock.ForegroundProperty, "ButtonPrimaryBg");
                container.Children.Add(MakeSliderRow("🌗", sliderC, txtC, new Thickness(0, 0, 0, 4)));
            }
            else if (entry.IsWmi)
            {
                var note = new TextBlock
                {
                    Text = "Painel do notebook — somente brilho",
                    FontSize = 9, Opacity = 0.65, Margin = new Thickness(0, 0, 0, 4)
                };
                note.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
                container.Children.Add(note);
            }

            // Monitor sem DDC/CI nem WMI: brilho por software (escurecimento via overlay).
            if (entry.IsSoftware)
            {
                var swNote = new TextBlock
                {
                    Text = "🖌 Brilho por software (escurece a imagem) — DDC/CI indisponível. " +
                           "Para brilho real do backlight, ative \"DDC/CI\" no menu (OSD) do monitor.",
                    FontSize = 9, Opacity = 0.85, Margin = new Thickness(0, 0, 0, 4),
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xF9, 0xE2, 0xAF))
                };
                container.Children.Add(swNote);
            }

            var mc = new MonitorControl
            {
                Index = entry.Index, IsWmi = entry.IsWmi,
                IsSoftware   = entry.IsSoftware,
                OverlayKey   = entry.OverlayKey,
                GdiDevice    = entry.GdiDevice,
                HardwareId   = entry.HardwareId,
                ScreenLeft   = entry.ScreenLeft,
                ScreenTop    = entry.ScreenTop,
                ScreenWidth  = entry.ScreenWidth,
                ScreenHeight = entry.ScreenHeight,
                SliderBrightness = sliderB, TxtBrightness = txtB,
                SliderContrast   = sliderC, TxtContrast   = txtC,
                SupportsHdr      = entry.SupportsHdr,
                HdrEnabled       = entry.HdrEnabled,
                HdrAdapterIdLow  = entry.HdrAdapterIdLow,
                HdrAdapterIdHigh = entry.HdrAdapterIdHigh,
                HdrTargetId      = entry.HdrTargetId
            };
            _monitorControls.Add(mc);

            if (entry.SupportsHdr)
            {
                container.Children.Add(MakeHdrButton(mc));
                // HDR do menu do monitor: só por DDC/CI (painel de notebook e
                // monitor sem DDC não têm por onde receber o comando).
                if (!entry.IsWmi && !entry.IsSoftware)
                    container.Children.Add(MakeOsdHdrButton(mc));
            }

            // Ultrawide (21:9 e mais largos): oferece o modo 16:9 com barras
            // pretas, usado em CS/R6 e afins. A regra mora em GameArPolicy — ela
            // olha a resolução NATIVA do painel, porque pela atual o botão sumia
            // assim que o 16:9 era aplicado e não dava mais para reverter.
            var gameAr = DisplayResolutionService.DecideGameAr(
                mc.GdiDevice, FindGameArKey(mc.HardwareId) != null);
            if (GameArPolicy.ShouldOffer(gameAr))
                container.Children.Add(MakeGameArButton(mc, gameAr));

            // A barra é só a barra: quem se adapta à velocidade do monitor é o envio.
            LatestValueSender brightness = null!;
            brightness = new LatestValueSender(entry.Name, v => SendBrightness(mc, brightness, v),
                v => SettleBrightness(mc, v), mc.HdrEnabled ? HdrSettleMs : DdcConfirmMs)
                { MinIntervalMs = mc.HdrEnabled ? 0 : CableIntervalMs,
                  Rest = mc.HdrEnabled ? int.Parse(Environment.GetEnvironmentVariable("PCO_FOLGA") is { Length: > 0 } f ? f : "1") : 1 };
            if (mc.HdrEnabled) WatchGrab(sliderB, held => brightness.Held = held);
            int lastBrightness = (int)Math.Round(sliderB.Value);
            sliderB.ValueChanged += (_, ev) =>
            {
                if (!_initialized) return;
                int val = (int)Math.Round(ev.NewValue);
                // Por software é instantâneo: muda junto com a barra, na mesma
                // thread e sem arredondar.
                if (mc.IsSoftware && !(mc.HdrEnabled && !mc.SdrUnavailable))
                    SoftwareBrightnessService.SetBrightness(mc.OverlayKey, mc.ScreenLeft, mc.ScreenTop,
                        mc.ScreenWidth, mc.ScreenHeight, ev.NewValue);
                if (val == lastBrightness) return;   // arraste dentro do mesmo 1%
                lastBrightness = val;
                txtB.Text = $"{val}%";
                if (!mc.IsSoftware || (mc.HdrEnabled && !mc.SdrUnavailable)) brightness.Post(val);
            };

            if (sliderC != null && txtC != null)
            {
                var capturedTxtC = txtC;
                bool SendContrast(int v) => MonitorService.SetContrastForIndex(mc.Index, v);
                var contrast = new LatestValueSender(entry.Name + " contraste",
                    SendContrast, SendContrast, DdcConfirmMs) { MinIntervalMs = CableIntervalMs };
                int lastContrast = (int)Math.Round(sliderC.Value);
                sliderC.ValueChanged += (_, ev) =>
                {
                    if (!_initialized || !entry.SupportsContrast) return;
                    int val = (int)Math.Round(ev.NewValue);
                    if (val == lastContrast) return;
                    lastContrast = val;
                    capturedTxtC.Text = $"{val}%";
                    contrast.Post(val);
                };
            }

            return container;
        }

        /// <summary>
        /// Parado por este tempo, o último valor é reenviado: pelo cabo (DDC/CI) o
        /// monitor às vezes aceita o comando e não obedece.
        /// </summary>
        private const int DdcConfirmMs = 200;

        /// <summary>Intervalo entre comandos pelo cabo durante um arraste.</summary>
        private const int CableIntervalMs = 80;

        /// <summary>
        /// Barra do HDR solta há este tempo: grava de vez. A gravação pausa a tela, e
        /// quem arrasta várias vezes seguidas não pode encontrá-la no meio do caminho.
        /// </summary>
        private const int HdrSettleMs = 800;

        /// <summary>Um passo do arraste, fora da thread de UI (ver LatestValueSender).</summary>
        private static bool SendBrightness(MonitorControl mc, LatestValueSender sender, int percent)
        {
            // HDR ativo: ajusta o brilho do conteúdo SDR (DDC/gamma são ignorados
            // pelo monitor em HDR). Se a chamada falhar (Windows antigo), cai nos
            // caminhos normais abaixo.
            if (mc.HdrEnabled && !mc.SdrUnavailable)
            {
                if (!mc.NoLiveHdr)
                {
                    if (HdrService.DragSdrBrightness(MonitorService.HandleOf(mc.GdiDevice),
                            mc.HdrAdapterIdLow, mc.HdrAdapterIdHigh, mc.HdrTargetId, percent)) return true;
                    Logger.Warn($"Brilho: sem ajuste ao vivo no HDR de {mc.GdiDevice} — gravando a cada passo");
                    mc.NoLiveHdr = true;
                    sender.MinIntervalMs = 300;    // cada gravação pausa a tela: bem espaçadas
                }
                if (SaveHdrBrightness(mc, percent)) return true;
                mc.SdrUnavailable = true;
                sender.MinIntervalMs = CableIntervalMs;
            }
            if (mc.IsWmi) return MonitorService.SetWmiBrightness(percent);
            if (mc.IsSoftware)
                return SoftwareBrightnessService.SetBrightness(mc.OverlayKey, mc.ScreenLeft, mc.ScreenTop,
                    mc.ScreenWidth, mc.ScreenHeight, percent);
            return MonitorService.SetBrightnessForIndex(mc.Index, percent);
        }

        /// <summary>A barra parou: o que falta para o valor valer de vez.</summary>
        private static bool SettleBrightness(MonitorControl mc, int percent)
        {
            if (mc.HdrEnabled && !mc.SdrUnavailable) return SaveHdrBrightness(mc, percent);
            return mc.IsWmi || mc.IsSoftware || MonitorService.SetBrightnessForIndex(mc.Index, percent);
        }

        private static bool SaveHdrBrightness(MonitorControl mc, int percent) =>
            HdrService.SetSdrBrightness(mc.HdrAdapterIdLow, mc.HdrAdapterIdHigh, mc.HdrTargetId, percent);

        /// <summary>Avisa quando a barra é pega e quando é solta.</summary>
        private static void WatchGrab(Slider slider, Action<bool> held)
        {
            slider.AddHandler(PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler((_, _) => held(true)), handledEventsToo: true);
            slider.AddHandler(PreviewMouseLeftButtonUpEvent,
                new MouseButtonEventHandler((_, _) => held(false)), handledEventsToo: true);
            slider.AddHandler(LostMouseCaptureEvent, new MouseEventHandler((_, e) =>
            {
                if (e.LeftButton == MouseButtonState.Released) held(false);
            }), handledEventsToo: true);
        }

        /// <summary>
        /// Clicar em qualquer ponto da barra leva o controle até lá, e segurando
        /// já arrasta — sem precisar acertar o botão.
        /// </summary>
        private static void EnableGrabAnywhere(Slider slider)
        {
            slider.IsMoveToPointEnabled = true;
            slider.LargeChange = 10;
            slider.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((_, e) =>
            {
                // Handled = o próprio Slider acabou de pular até o ponto clicado;
                // clique em cima do botão segue o caminho normal.
                if (!e.Handled || slider.Template.FindName("PART_Track", slider)
                        is not Track { Thumb: { } thumb }) return;
                slider.UpdateLayout();
                thumb.RaiseEvent(new MouseButtonEventArgs(e.MouseDevice, e.Timestamp, MouseButton.Left)
                    { RoutedEvent = MouseLeftButtonDownEvent });
            }), handledEventsToo: true);
        }

        private static Grid MakeSliderRow(string icon, Slider slider, TextBlock txtValue, Thickness margin)
        {
            EnableGrabAnywhere(slider);
            var grid = new Grid { Margin = margin };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });

            var ic = new TextBlock { Text = icon, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(ic, 0);
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(txtValue, 2);

            grid.Children.Add(ic);
            grid.Children.Add(slider);
            grid.Children.Add(txtValue);
            return grid;
        }
    }
}
