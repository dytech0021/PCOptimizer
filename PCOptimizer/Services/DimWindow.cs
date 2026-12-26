using System;
using System.Runtime.InteropServices;

namespace PCOptimizer.Services
{
    /// <summary>
    /// Camada preta que escurece uma tela. Janela Win32 pura, com opacidade
    /// única: quem mistura é o compositor do Windows, então mudar o valor não
    /// redesenha nada. (Uma janela WPF transparente do tamanho da tela refazia o
    /// bitmap inteiro a cada passo do slider e travava a interface.)
    /// Use só na thread de UI, que tem o laço de mensagens.
    /// </summary>
    internal sealed class DimWindow : IDisposable
    {
        private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public uint cbSize, style;
            public IntPtr lpfnWndProc;
            public int cbClsExtra, cbWndExtra;
            public IntPtr hInstance, hIcon, hCursor, hbrBackground;
            public string? lpszMenuName;
            public string lpszClassName;
            public IntPtr hIconSm;
        }

        [DllImport("user32.dll", EntryPoint = "RegisterClassExW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(uint exStyle, string className, string title, uint style,
            int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
        private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")]
        private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")]
        private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        [DllImport("gdi32.dll")]
        private static extern IntPtr GetStockObject(int index);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string? name);

        private const string ClassName = "PCOptimizerDimOverlay";
        private const int BLACK_BRUSH = 4, SW_HIDE = 0;
        private const uint WS_POPUP = 0x80000000, LWA_ALPHA = 0x2;
        // Por cima de tudo, atravessada pelo mouse, sem foco e fora do Alt+Tab
        private const uint ExStyle = 0x8 /*TOPMOST*/ | 0x20 /*TRANSPARENT*/ | 0x80 /*TOOLWINDOW*/
                                   | 0x80000 /*LAYERED*/ | 0x08000000 /*NOACTIVATE*/;
        private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
        // Win10 2004+: fora de qualquer captura de tela (AnyDesk, prints, OBS),
        // mas visível localmente. Em versões antigas a chamada só falha.
        private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
        private static readonly IntPtr HWND_TOPMOST = new(-1);

        private static readonly WndProc Proc = DefWindowProc;   // referência viva: o Windows guarda o ponteiro
        private static bool _registered;

        private IntPtr _hwnd;
        private (int L, int T, int W, int H) _bounds;

        public bool IsVisible { get; private set; }

        private bool EnsureCreated()
        {
            if (_hwnd != IntPtr.Zero) return true;
            IntPtr instance = GetModuleHandle(null);
            if (!_registered)
            {
                var wc = new WNDCLASSEX
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc),
                    hInstance = instance,
                    hbrBackground = GetStockObject(BLACK_BRUSH),
                    lpszClassName = ClassName
                };
                _registered = RegisterClassEx(ref wc) != 0;
            }
            _hwnd = CreateWindowEx(ExStyle, ClassName, ClassName, WS_POPUP, 0, 0, 1, 1,
                                   IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero)
            {
                Logger.Warn($"Escurecimento: não consegui criar a camada (erro {Marshal.GetLastWin32Error()})");
                return false;
            }
            SetWindowDisplayAffinity(_hwnd, WDA_EXCLUDEFROMCAPTURE);
            return true;
        }

        /// <summary>Mostra com a opacidade dada (0–1) sobre a área em pixels físicos.</summary>
        public bool Show(int left, int top, int width, int height, double opacity)
        {
            if (!EnsureCreated()) return false;
            // Opacidade ANTES de aparecer; se falhar, não mostra: seria tela preta.
            if (!SetLayeredWindowAttributes(_hwnd, 0, (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255), LWA_ALPHA))
            {
                Hide();
                return false;
            }
            var bounds = (left, top, width, height);
            if (IsVisible && bounds == _bounds) return true;
            _bounds = bounds;
            IsVisible = SetWindowPos(_hwnd, HWND_TOPMOST, left, top, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            return IsVisible;
        }

        public void BringToTop()
        {
            if (IsVisible)
                SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        public void Hide()
        {
            if (_hwnd != IntPtr.Zero) ShowWindow(_hwnd, SW_HIDE);
            IsVisible = false;
        }

        public void Dispose()
        {
            if (_hwnd != IntPtr.Zero) DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
            IsVisible = false;
        }
    }
}
