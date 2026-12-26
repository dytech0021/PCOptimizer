using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PCOptimizer.Services
{
    /// <summary>
    /// Liga e desliga monitores individualmente (desanexar/reanexar da área de
    /// trabalho), como faz o "Mostrar apenas em 1" das Configurações do Windows,
    /// mas escolhendo QUAL monitor. A resolução e a posição são guardadas antes
    /// de desanexar, para a reativação devolver a tela ao lugar de onde saiu.
    ///
    /// Um monitor desanexado some das enumerações normais — por isso a listagem
    /// aqui usa EnumDisplayDevices, que enxerga anexados e desanexados.
    /// </summary>
    public static class MonitorEnableService
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplayDevices(string? device, uint devNum,
            ref DISPLAY_DEVICE dd, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DEVMODE dm);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsEx(string? deviceName, ref DEVMODE dm,
            IntPtr hwnd, uint flags, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsEx(string? deviceName, IntPtr dm,
            IntPtr hwnd, uint flags, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]  public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public uint StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion;
            public short dmDriverVersion;
            public short dmSize;
            public short dmDriverExtra;
            public int   dmFields;
            public int   dmPositionX;
            public int   dmPositionY;
            public int   dmDisplayOrientation;
            public int   dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int   dmBitsPerPel;
            public int   dmPelsWidth;
            public int   dmPelsHeight;
            public int   dmDisplayFlags;
            public int   dmDisplayFrequency;
            public int   dmICMMethod;
            public int   dmICMIntent;
            public int   dmMediaType;
            public int   dmDitherType;
            public int   dmReserved1;
            public int   dmReserved2;
            public int   dmPanningWidth;
            public int   dmPanningHeight;
        }

        private const int  ENUM_CURRENT_SETTINGS = -1;
        private const uint CDS_UPDATEREGISTRY = 0x00000001;
        private const uint CDS_SET_PRIMARY    = 0x00000010;
        private const uint CDS_NORESET        = 0x10000000;
        private const int  DM_POSITION    = 0x00000020;
        private const int  DM_PELSWIDTH   = 0x00080000;
        private const int  DM_PELSHEIGHT  = 0x00100000;
        private const int  DM_DISPLAYFREQUENCY   = 0x00400000;
        private const int  DM_DISPLAYORIENTATION = 0x00000080;
        private const int  DISP_CHANGE_SUCCESSFUL = 0;

        private const uint ATTACHED_TO_DESKTOP = 0x1;
        private const uint PRIMARY_DEVICE      = 0x4;
        private const uint MIRRORING_DRIVER    = 0x8;

        public sealed class DisplayDeviceInfo
        {
            public string Device { get; init; } = "";   // \\.\DISPLAY1
            public string Description { get; init; } = "";
            public bool Attached { get; init; }
            public bool Primary { get; init; }
        }

        private static DEVMODE NewDevMode() => new() { dmSize = (short)Marshal.SizeOf<DEVMODE>() };

        /// <summary>Todas as saídas de vídeo reais — anexadas E desanexadas.</summary>
        public static List<DisplayDeviceInfo> ListAll()
        {
            var list = new List<DisplayDeviceInfo>();
            try
            {
                for (uint i = 0; ; i++)
                {
                    var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                    if (!EnumDisplayDevices(null, i, ref dd, 0)) break;

                    // Ignora drivers de espelhamento (ferramentas de acesso remoto)
                    if ((dd.StateFlags & MIRRORING_DRIVER) != 0) continue;

                    list.Add(new DisplayDeviceInfo
                    {
                        Device      = dd.DeviceName,
                        Description = GetMonitorDescription(dd.DeviceName, dd.DeviceString),
                        Attached    = (dd.StateFlags & ATTACHED_TO_DESKTOP) != 0,
                        Primary     = (dd.StateFlags & PRIMARY_DEVICE) != 0
                    });
                }
            }
            catch (Exception ex) { Logger.Error(ex, "MonitorEnableService.ListAll"); }
            return list;
        }

        /// <summary>Nome do monitor ligado nessa saída (cai no do adaptador se não houver).</summary>
        private static string GetMonitorDescription(string device, string fallback)
        {
            try
            {
                var mon = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                if (EnumDisplayDevices(device, 0, ref mon, 0) &&
                    !string.IsNullOrWhiteSpace(mon.DeviceString))
                    return mon.DeviceString;
            }
            catch { }
            return fallback;
        }

        /// <summary>Quantos monitores estão ativos agora.</summary>
        public static int AttachedCount()
        {
            int n = 0;
            foreach (var d in ListAll()) if (d.Attached) n++;
            return n;
        }

        /// <summary>
        /// Desativa (desanexa) um monitor. Guarda resolução, taxa e posição para a
        /// reativação. NÃO desativa se for o último ativo — ficar sem imagem
        /// nenhuma seria irreversível pela própria interface do app.
        /// </summary>
        public static (bool Ok, string Message) Disable(string device)
        {
            try
            {
                if (AttachedCount() <= 1)
                    return (false, "Este é o único monitor ativo — não dá para desativar");

                if (ReadMode(device) is not MonitorMode cur)
                    return (false, "Não consegui ler o modo atual do monitor");

                // Guarda para restaurar depois — sempre na posição do arranjo
                // original, mesmo com "só esta tela" ativo.
                var (dx, dy) = SoloOffset();
                SettingsService.Current.DisabledMonitors[device] = cur.Shift(dx, dy).Format();
                SettingsService.Save();

                int rc = StageDetach(device);
                if (rc != DISP_CHANGE_SUCCESSFUL)
                {
                    SettingsService.Current.DisabledMonitors.Remove(device);
                    SettingsService.Save();
                    return (false, $"O Windows recusou desativar (código {rc})");
                }

                Apply();
                MonitorService.MarkDisplaysChanged();
                return (true, "Monitor desativado");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "MonitorEnableService.Disable");
                return (false, "Erro: " + ex.Message);
            }
        }

        /// <summary>Reativa um monitor, devolvendo-o à resolução e posição de antes.</summary>
        public static (bool Ok, string Message) Enable(string device)
        {
            try
            {
                var st = SettingsService.Current;
                // Última que faltava depois do "só esta tela": devolve o arranjo
                // inteiro, com a principal de antes.
                if (st.SoloLayout.Count > 0 && st.DisabledMonitors.Count == 1
                    && st.DisabledMonitors.ContainsKey(device))
                    return EnableAll();

                if (SavedOrNativeMode(device) is not MonitorMode mode)
                    return (false, "Não consegui descobrir a resolução do monitor");

                var (dx, dy) = SoloOffset();
                int rc = StageAttach(device, mode.Shift(-dx, -dy), primary: false);
                if (rc != DISP_CHANGE_SUCCESSFUL)
                    return (false, $"O Windows recusou reativar (código {rc})");

                Apply();
                SettingsService.Current.DisabledMonitors.Remove(device);
                SettingsService.Save();
                MonitorService.MarkDisplaysChanged();
                return (true, "Monitor reativado");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "MonitorEnableService.Enable");
                return (false, "Erro: " + ex.Message);
            }
        }

        /// <summary>Efetiva as mudanças acumuladas com CDS_NORESET.</summary>
        private static int Apply()
            => ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);

        private static MonitorMode? ReadMode(string device)
        {
            var cur = NewDevMode();
            return EnumDisplaySettings(device, ENUM_CURRENT_SETTINGS, ref cur) && cur.dmPelsWidth > 0
                ? new MonitorMode(cur.dmPelsWidth, cur.dmPelsHeight, cur.dmDisplayFrequency,
                                  cur.dmPositionX, cur.dmPositionY, cur.dmDisplayOrientation)
                : null;
        }

        /// <summary>Modo guardado; sem registro (ou corrompido), o preferido do monitor.</summary>
        private static MonitorMode? SavedOrNativeMode(string device)
        {
            var st = SettingsService.Current;
            if (st.DisabledMonitors.TryGetValue(device, out var saved)
                && MonitorMode.Parse(saved) is MonitorMode m) return m;
            if (ReadMode(device) is MonitorMode cur) return cur;
            return DisplayResolutionService.GetNative(device) is { } nat
                ? new MonitorMode(nat.W, nat.H, 0, 0, 0) : null;
        }

        /// <summary>Prepara (sem efetivar) uma tela na área de trabalho.</summary>
        private static int StageAttach(string device, MonitorMode m, bool primary)
        {
            var dm = NewDevMode();
            dm.dmFields     = DM_POSITION | DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYORIENTATION;
            dm.dmPelsWidth  = m.Width;
            dm.dmPelsHeight = m.Height;
            dm.dmPositionX  = m.X;
            dm.dmPositionY  = m.Y;
            dm.dmDisplayOrientation = m.Orientation;
            if (m.Hz > 0)
            {
                dm.dmFields |= DM_DISPLAYFREQUENCY;
                dm.dmDisplayFrequency = m.Hz;
            }
            return ChangeDisplaySettingsEx(device, ref dm, IntPtr.Zero,
                CDS_UPDATEREGISTRY | CDS_NORESET | (primary ? CDS_SET_PRIMARY : 0), IntPtr.Zero);
        }

        /// <summary>Prepara (sem efetivar) a retirada de uma tela: modo 0x0 desanexa.</summary>
        private static int StageDetach(string device)
        {
            var dm = NewDevMode();
            dm.dmFields = DM_POSITION | DM_PELSWIDTH | DM_PELSHEIGHT;
            return ChangeDisplaySettingsEx(device, ref dm, IntPtr.Zero,
                CDS_UPDATEREGISTRY | CDS_NORESET, IntPtr.Zero);
        }

        // ── Deixar só uma tela ────────────────────────────────────────────────

        private static Dictionary<string, MonitorMode> SoloLayout()
        {
            var d = new Dictionary<string, MonitorMode>(StringComparer.OrdinalIgnoreCase);
            foreach (var (device, text) in SettingsService.Current.SoloLayout)
                if (MonitorMode.Parse(text) is MonitorMode m) d[device] = m;
            return d;
        }

        private static (int Dx, int Dy) SoloOffset()
        {
            string? solo = SettingsService.Current.SoloMonitor;
            return solo == null ? (0, 0) : MonitorLayoutPolicy.Offset(SoloLayout(), solo, ReadMode(solo));
        }

        /// <summary>Como as telas e as configurações estavam, para desfazer na hora.</summary>
        public sealed class Snapshot
        {
            internal Dictionary<string, MonitorMode> Attached { get; } = new(StringComparer.OrdinalIgnoreCase);
            internal string? Primary { get; set; }
            internal string? Solo { get; init; }
            internal string? PrevPrimary { get; init; }
            internal Dictionary<string, string> Layout { get; init; } = new();
            internal Dictionary<string, string> Disabled { get; init; } = new();
        }

        private static Snapshot? TakeSnapshot()
        {
            var st = SettingsService.Current;
            var s = new Snapshot
            {
                Solo = st.SoloMonitor, PrevPrimary = st.SoloPrevPrimary,
                Layout = new(st.SoloLayout), Disabled = new(st.DisabledMonitors)
            };
            foreach (var d in ListAll())
            {
                if (!d.Attached) continue;
                if (ReadMode(d.Device) is not MonitorMode m) return null;
                s.Attached[d.Device] = m;
                if (d.Primary) s.Primary = d.Device;
            }
            return s.Attached.Count > 0 && s.Primary != null ? s : null;
        }

        /// <summary>Prepara as telas pedidas, retira as outras e efetiva de uma vez.</summary>
        private static int ApplyLayout(IReadOnlyDictionary<string, MonitorMode> wanted, string primary)
        {
            int rc = StageAttach(primary, wanted[primary], primary: true);
            if (rc != DISP_CHANGE_SUCCESSFUL) return rc;
            foreach (var (device, mode) in wanted)
            {
                if (device.Equals(primary, StringComparison.OrdinalIgnoreCase)) continue;
                rc = StageAttach(device, mode, primary: false);
                if (rc != DISP_CHANGE_SUCCESSFUL) return rc;
            }
            foreach (var d in ListAll())
            {
                if (!d.Attached || wanted.ContainsKey(d.Device)) continue;
                rc = StageDetach(d.Device);
                if (rc != DISP_CHANGE_SUCCESSFUL) return rc;
            }
            return Apply();
        }

        /// <summary>
        /// Deixa ativa SÓ a tela escolhida, que vira a principal. Guarda o arranjo
        /// de todas para <see cref="EnableAll"/>. Se o Windows recusar qualquer
        /// passo, tudo volta como estava.
        /// </summary>
        public static (bool Ok, string Message, Snapshot? Undo) KeepOnly(string device)
        {
            try
            {
                if (TakeSnapshot() is not Snapshot before)
                    return (false, "Não consegui ler o arranjo atual das telas", null);
                if (before.Attached.Count == 1 && before.Attached.ContainsKey(device))
                    return (false, "Esta já é a única tela ativa", null);

                var layout = SoloLayout();
                MonitorMode? found = layout.TryGetValue(device, out var l) ? l
                    : before.Attached.TryGetValue(device, out var a) ? a : SavedOrNativeMode(device);
                if (found is not MonitorMode target)
                    return (false, "Não consegui descobrir a resolução do monitor", null);

                var original = MonitorLayoutPolicy.MergeOriginal(
                    layout, before.Solo, before.Attached, device, target);
                // O modo em uso agora vale mais que o guardado; a posição é sempre (0,0).
                var now = before.Attached.TryGetValue(device, out var cur) ? cur : target;

                // Grava ANTES de mexer: se o app cair no meio, "Reativar todas" ainda sabe voltar.
                var st = SettingsService.Current;
                st.SoloMonitor = device;
                st.SoloPrevPrimary = before.Solo != null ? before.PrevPrimary : before.Primary;
                st.SoloLayout = new();
                foreach (var (d, m) in original) st.SoloLayout[d] = m.Format();
                foreach (var d in before.Attached.Keys) st.DisabledMonitors[d] = original[d].Format();
                st.DisabledMonitors.Remove(device);
                SettingsService.Save();

                int rc = ApplyLayout(new Dictionary<string, MonitorMode>(StringComparer.OrdinalIgnoreCase)
                    { [device] = now with { X = 0, Y = 0 } }, device);
                MonitorService.MarkDisplaysChanged();
                if (rc != DISP_CHANGE_SUCCESSFUL)
                {
                    Undo(before);
                    return (false, $"O Windows recusou deixar só esta tela (código {rc})", null);
                }
                Logger.Info($"Telas: só {device} ativa ({before.Attached.Count} antes)");
                return (true, "Só a tela escolhida está ativa", before);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "MonitorEnableService.KeepOnly");
                return (false, "Erro: " + ex.Message, null);
            }
        }

        /// <summary>Volta exatamente ao que era antes do <see cref="KeepOnly"/>.</summary>
        public static (bool Ok, string Message) Undo(Snapshot before)
        {
            try
            {
                int rc = ApplyLayout(before.Attached, before.Primary!);
                MonitorService.MarkDisplaysChanged();
                if (rc != DISP_CHANGE_SUCCESSFUL)
                {
                    Logger.Warn($"Telas: desfazer recusado (código {rc}) — estendendo todas");
                    if (!MonitorTopologyService.ExtendAll())
                        return (false, "Não consegui desfazer — use Win + P → Estender");
                }
                var st = SettingsService.Current;
                st.SoloMonitor = before.Solo;
                st.SoloPrevPrimary = before.PrevPrimary;
                st.SoloLayout = new(before.Layout);
                st.DisabledMonitors = new(before.Disabled);
                SettingsService.Save();
                return (true, "Desfeito — as telas voltaram como estavam");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "MonitorEnableService.Undo");
                return (false, "Erro: " + ex.Message);
            }
        }

        /// <summary>Reativa todas as telas que o app desativou, no arranjo original.</summary>
        public static (bool Ok, string Message) EnableAll()
        {
            try
            {
                var st = SettingsService.Current;
                var wanted = SoloLayout();
                if (wanted.Count == 0)
                {
                    int total = st.DisabledMonitors.Count, n = EnableAllSaved();
                    return (n == total, n == total ? "Todas as telas reativadas" : $"{n} de {total} telas reativadas");
                }

                foreach (var (d, text) in st.DisabledMonitors)
                    if (MonitorMode.Parse(text) is MonitorMode m) wanted.TryAdd(d, m);
                // Tela ligada por fora enquanto isso: fica, na posição equivalente.
                var (dx, dy) = SoloOffset();
                foreach (var d in ListAll())
                    if (d.Attached && ReadMode(d.Device) is MonitorMode m) wanted.TryAdd(d.Device, m.Shift(dx, dy));

                string primary = st.SoloPrevPrimary != null && wanted.ContainsKey(st.SoloPrevPrimary)
                    ? st.SoloPrevPrimary : st.SoloMonitor!;
                wanted[primary] = wanted[primary] with { X = 0, Y = 0 };

                int rc = ApplyLayout(wanted, primary);
                MonitorService.MarkDisplaysChanged();
                string msg = "Todas as telas reativadas";
                if (rc != DISP_CHANGE_SUCCESSFUL)
                {
                    // Saída renumerada ou monitor desplugado: o Windows ainda sabe estender.
                    Logger.Warn($"Telas: arranjo original recusado (código {rc}) — estendendo todas");
                    if (!MonitorTopologyService.ExtendAll())
                        return (false, $"O Windows recusou reativar (código {rc}) — use Win + P → Estender");
                    msg = "Telas reativadas — confira a posição delas no Windows";
                }

                st.SoloMonitor = null;
                st.SoloPrevPrimary = null;
                st.SoloLayout = new();
                st.DisabledMonitors = new();
                SettingsService.Save();
                return (true, msg);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "MonitorEnableService.EnableAll");
                return (false, "Erro: " + ex.Message);
            }
        }

        /// <summary>Reativa TUDO que o app desativou — saída de emergência.</summary>
        public static int EnableAllSaved()
        {
            int n = 0;
            foreach (var dev in new List<string>(SettingsService.Current.DisabledMonitors.Keys))
                if (Enable(dev).Ok) n++;
            return n;
        }
    }
}
