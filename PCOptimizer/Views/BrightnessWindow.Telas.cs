using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PCOptimizer.Services;

namespace PCOptimizer.Views
{
    // Parte da janela de brilho: ligar e desligar saídas de vídeo.
    public partial class BrightnessWindow
    {
        private void Displays_Toggle(object sender, MouseButtonEventArgs e)
        {
            bool show = DisplaysPanel.Visibility != Visibility.Visible;
            DisplaysPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            TxtDisplaysArrow.Text = show ? "▾" : "▸";
            if (show) BuildDisplayToggles();
        }

        /// <summary>
        /// Uma linha por saída de vídeo, com botão de ligar/desligar. Usa a lista
        /// que enxerga também as telas desanexadas — senão não haveria como
        /// reativar o que foi desligado.
        /// </summary>
        private void BuildDisplayToggles()
        {
            PnlDisplayToggles.Children.Clear();
            var devices = MonitorEnableService.ListAll();
            var saved = SettingsService.Current.DisabledMonitors;
            int active = devices.Count(d => d.Attached);

            if (saved.Count > 0)
            {
                var all = new Button
                {
                    Content = "Reativar todas as telas", FontSize = 11,
                    Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 0, 10),
                    Cursor = Cursors.Hand, BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                all.SetResourceReference(Control.BackgroundProperty, "AccentBoxBg");
                all.SetResourceReference(Control.ForegroundProperty, "AccentBoxFg");
                all.SetResourceReference(Control.BorderBrushProperty, "AccentBoxBorder");
                all.Click += async (_, _) => await ChangeDisplaysAsync(
                    "Reativando todas as telas...", MonitorEnableService.EnableAll);
                PnlDisplayToggles.Children.Add(all);
            }

            foreach (var d in devices)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var name = new TextBlock
                {
                    Text = DisplayNameOf(d),
                    FontSize = 11, FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                name.ToolTip = name.Text;
                name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
                var sub = new TextBlock
                {
                    Text = !d.Attached ? "Desativada" : d.Primary ? "Ativa · principal" : "Ativa",
                    FontSize = 9, Opacity = 0.7
                };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
                label.Children.Add(name);
                label.Children.Add(sub);
                row.Children.Add(label);

                var btn = new Button
                {
                    Content = d.Attached ? "Desativar" : "Ativar",
                    FontSize = 10, Padding = new Thickness(10, 5, 10, 5),
                    Cursor = Cursors.Hand, BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(btn, 2);
                if (d.Attached)
                {
                    btn.Background  = Brushes.Transparent;
                    btn.Foreground  = new SolidColorBrush(Color.FromRgb(0xF3, 0x8B, 0xA8));
                    btn.BorderBrush = new SolidColorBrush(Color.FromRgb(0x5A, 0x2A, 0x35));
                }
                else
                {
                    btn.SetResourceReference(Control.BackgroundProperty, "AccentBoxBg");
                    btn.SetResourceReference(Control.ForegroundProperty, "AccentBoxFg");
                    btn.SetResourceReference(Control.BorderBrushProperty, "AccentBoxBorder");
                }

                string dev = d.Device;
                bool attached = d.Attached;
                btn.Click += async (_, _) => await ChangeDisplaysAsync(
                    attached ? "Desativando monitor..." : "Reativando monitor...",
                    () => attached ? MonitorEnableService.Disable(dev) : MonitorEnableService.Enable(dev));

                // "Só esta": desativa todas as outras de uma vez. Não aparece em
                // saída sem monitor nem quando ela já é a única.
                if (d.Attached ? active > 1 : saved.ContainsKey(dev))
                {
                    var only = new Button
                    {
                        Content = "Só esta", FontSize = 10, Padding = new Thickness(10, 5, 10, 5),
                        Margin = new Thickness(6, 0, 6, 0), Cursor = Cursors.Hand,
                        BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = "Desativa todas as outras telas e deixa só esta"
                    };
                    only.SetResourceReference(Control.BackgroundProperty, "AccentBoxBg");
                    only.SetResourceReference(Control.ForegroundProperty, "AccentBoxFg");
                    only.SetResourceReference(Control.BorderBrushProperty, "AccentBoxBorder");
                    string title = name.Text;
                    only.Click += async (_, _) => await KeepOnlyAsync(dev, title);
                    Grid.SetColumn(only, 1);
                    row.Children.Add(only);
                }
                row.Children.Add(btn);
                PnlDisplayToggles.Children.Add(row);
            }
        }

        /// <summary>Apelido ou modelo da tela; desativada, o último nome conhecido.</summary>
        private static string DisplayNameOf(MonitorEnableService.DisplayDeviceInfo d) =>
            SettingsService.Current.MonitorDeviceNames.TryGetValue(d.Device, out var n) ? n : d.Description;

        /// <summary>Guarda o nome de cada saída enquanto a tela está ativa e dá para ler.</summary>
        private static void RememberDisplayNames(List<MonitorEntry> entries)
        {
            var st = SettingsService.Current;
            bool changed = false;
            foreach (var e in entries)
            {
                if (string.IsNullOrEmpty(e.GdiDevice)) continue;
                string n = st.MonitorAliases.TryGetValue(e.HardwareId, out var alias) ? alias : e.Name;
                if (string.IsNullOrWhiteSpace(n)
                    || st.MonitorDeviceNames.TryGetValue(e.GdiDevice, out var old) && old == n) continue;
                st.MonitorDeviceNames[e.GdiDevice] = n;
                changed = true;
            }
            if (changed) SettingsService.Save();
        }

        /// <summary>
        /// Mexe nas telas com a lista travada, preservando o HDR das que ficam e
        /// calando a correção automática de cor.
        /// </summary>
        private async Task ChangeDisplaysAsync(string progress, Func<(bool Ok, string Message)> change)
        {
            PnlDisplayToggles.IsEnabled = false;
            try
            {
                TxtStatus.Text = progress;
                var hdrWasOn = HdrService.SnapshotHdrOnTargets();
                RemoteAccessService.SuppressAutoFixFor(20);

                var r = await Task.Run(change);

                await Task.Delay(1500);      // o vídeo precisa assentar
                await Task.Run(() => HdrService.RestoreHdrOnTargets(hdrWasOn));
                BringBackToScreen();
                await ReloadMonitorsAsync();
                BuildDisplayToggles();
                TxtStatus.Text = r.Message;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Brightness.ChangeDisplays");
                TxtStatus.Text = "Erro: " + ex.Message;
            }
            finally { PnlDisplayToggles.IsEnabled = true; }
        }

        private async Task KeepOnlyAsync(string device, string title)
        {
            if (RemoteAccessService.IsActive)
            {
                TxtStatus.Text = "Saia do Modo Acesso Remoto antes de escolher uma tela";
                return;
            }

            MonitorEnableService.Snapshot? undo = null;
            await ChangeDisplaysAsync($"Deixando só {title}...", () =>
            {
                var r = MonitorEnableService.KeepOnly(device);
                undo = r.Undo;
                return (r.Ok, r.Message);
            });
            if (undo == null) return;

            // A tela escolhida pode estar desligada ou em outra entrada: sem
            // resposta, volta sozinho — ninguém fica sem imagem.
            if (!new KeepDisplayWindow(title) { Owner = this }.Ask())
                await ChangeDisplaysAsync("Desfazendo...", () => MonitorEnableService.Undo(undo));
        }

        /// <summary>A janela estava numa tela que saiu: traz para a que ficou.</summary>
        private void BringBackToScreen()
        {
            var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                                  SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (screen.Contains(new Point(Left + ActualWidth / 2, Top + 20))) return;
            var area = SystemParameters.WorkArea;
            Left = area.Left + Math.Max(0, (area.Width - ActualWidth) / 2);
            Top  = area.Top + Math.Max(0, (area.Height - ActualHeight) / 2);
        }
    }
}
