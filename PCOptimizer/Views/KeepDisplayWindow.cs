using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace PCOptimizer.Views
{
    /// <summary>
    /// "Manter só esta tela?" com contagem, como o Windows faz ao trocar de
    /// resolução: sem resposta, vale o desfazer.
    /// </summary>
    internal sealed class KeepDisplayWindow : Window
    {
        private const int Seconds = 15;
        private readonly TextBlock _count = new() { FontSize = 12, Margin = new Thickness(0, 8, 0, 16) };
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
        private int _left = Seconds;

        public KeepDisplayWindow(string displayName)
        {
            Title = "PC Optimizer — Telas";
            Width = 380;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty, "WindowBg");

            var question = new TextBlock
            {
                Text = $"Manter só {displayName} ativa?", FontSize = 15,
                FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
            };
            question.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            _count.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

            var keep = new Button { Content = "Manter", Padding = new Thickness(18, 7, 18, 7), IsDefault = true };
            keep.SetResourceReference(Control.BackgroundProperty, "AccentBoxBg");
            keep.SetResourceReference(Control.ForegroundProperty, "AccentBoxFg");
            keep.SetResourceReference(Control.BorderBrushProperty, "AccentBoxBorder");
            keep.Click += (_, _) => DialogResult = true;

            var undo = new Button
            {
                Content = "Desfazer", Padding = new Thickness(18, 7, 18, 7),
                Margin = new Thickness(0, 0, 8, 0), IsCancel = true
            };
            undo.SetResourceReference(Control.BackgroundProperty, "ButtonSecondaryBg");
            undo.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
            undo.SetResourceReference(Control.BorderBrushProperty, "BorderStrong");

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right
            };
            buttons.Children.Add(undo);
            buttons.Children.Add(keep);

            var root = new StackPanel { Margin = new Thickness(20) };
            root.Children.Add(question);
            root.Children.Add(_count);
            root.Children.Add(buttons);
            Content = root;

            ShowCount();
            _timer.Tick += (_, _) =>
            {
                if (--_left <= 0) { DialogResult = false; return; }
                ShowCount();
            };
            Closed += (_, _) => _timer.Stop();
        }

        /// <summary>true só se o usuário clicou em Manter a tempo.</summary>
        public bool Ask()
        {
            _timer.Start();
            return ShowDialog() == true;
        }

        private void ShowCount() =>
            _count.Text = $"Sem resposta, as telas voltam como estavam em {_left} s.";
    }
}
