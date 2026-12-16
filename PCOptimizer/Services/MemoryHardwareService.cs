using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;

namespace PCOptimizer.Services
{
    /// <summary>
    /// Diagnóstico da RAM física: o que limpar memória NÃO resolve. Pentes e
    /// canal, perfil EXPO/XMP, memória reservada pela GPU integrada e vazamento
    /// de driver no pool não paginado. Só lê — nada é alterado.
    /// Vale para qualquer PC: os avisos dependem do que for detectado.
    /// </summary>
    public static class MemoryHardwareService
    {
        public sealed record Snapshot(
            int DimmCount, string MemType, int RatedMts, int ConfiguredMts,
            long InstalledBytes, long VisibleBytes, long AvailableBytes,
            int LoadPercent, long NonPagedBytes);

        [DllImport("kernel32.dll")] private static extern bool GetPhysicallyInstalledSystemMemory(out ulong kb);

        [StructLayout(LayoutKind.Sequential)]
        private struct PERFORMANCE_INFORMATION
        {
            public uint cb;
            public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable,
                           SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
            public uint HandleCount, ProcessCount, ThreadCount;
        }
        [DllImport("psapi.dll")] private static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION p, uint cb);

        public static Snapshot Read()
        {
            int dimms = 0, rated = 0, conf = 0; string type = "RAM"; long wmiBytes = 0;
            try
            {
                using var s = new ManagementObjectSearcher(
                    "SELECT Capacity, Speed, ConfiguredClockSpeed, SMBIOSMemoryType FROM Win32_PhysicalMemory");
                foreach (ManagementObject o in s.Get())
                {
                    dimms++;
                    wmiBytes += Convert.ToInt64(o["Capacity"] ?? 0L);
                    rated = Math.Max(rated, Convert.ToInt32(o["Speed"] ?? 0));
                    int c = Convert.ToInt32(o["ConfiguredClockSpeed"] ?? 0);
                    if (c > 0) conf = conf == 0 ? c : Math.Min(conf, c);
                    type = Convert.ToInt32(o["SMBIOSMemoryType"] ?? 0) switch
                    {
                        34 => "DDR5", 35 => "LPDDR5", 26 => "DDR4", 30 => "LPDDR4", 24 => "DDR3", _ => type
                    };
                }
            }
            catch (Exception ex) { Logger.Error(ex, "MemoryHardwareService.Read/WMI"); }

            var m = new MemoryNative.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MemoryNative.MEMORYSTATUSEX>() };
            MemoryNative.GlobalMemoryStatusEx(ref m);
            long installed = GetPhysicallyInstalledSystemMemory(out ulong kb) ? (long)kb * 1024 : wmiBytes;

            long npp = 0;
            if (GetPerformanceInfo(out var p, (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>()))
                npp = (long)(p.KernelNonpaged.ToUInt64() * p.PageSize.ToUInt64());

            return new Snapshot(dimms, type, rated, conf, installed,
                (long)m.ullTotalPhys, (long)m.ullAvailPhys, (int)m.dwMemoryLoad, npp);
        }

        /// <summary>"16 GB DDR5-6000 · 1 pente · single channel"</summary>
        public static string Summary(Snapshot s)
        {
            string speed = s.ConfiguredMts > 0 ? $"-{s.ConfiguredMts}" : "";
            string pentes = s.DimmCount switch { 0 => "", 1 => " · 1 pente · single channel", _ => $" · {s.DimmCount} pentes" };
            return $"{s.InstalledBytes / (double)(1L << 30):F0} GB {s.MemType}{speed}{pentes}";
        }

        /// <summary>Linhas do diagnóstico: (ok, texto). Pura — coberta por teste.</summary>
        public static List<(bool Ok, string Text)> Diagnose(Snapshot s)
        {
            const long GB = 1L << 30;
            var r = new List<(bool, string)>();

            long reserved = Math.Max(0, s.InstalledBytes - s.VisibleBytes);
            r.Add(reserved > GB
                ? (false, $"Reservada para hardware: {reserved / (double)GB:F1} GB. A GPU integrada está ligada na BIOS " +
                          "pegando RAM do sistema. Se o PC usa placa de vídeo dedicada, desative a iGPU na BIOS.")
                : (true, $"Reservada para hardware: {reserved / 1048576} MB (normal)"));

            r.Add(s.NonPagedBytes > GB
                ? (false, $"Pool não paginado: {s.NonPagedBytes / (double)GB:F2} GB. Sinal de vazamento de driver: rede " +
                          "(Killer/Realtek) ou RGB (Armoury Crate, iCUE, Synapse). Atualize ou remova e reinicie; o normal é 250–550 MB.")
                : (true, $"Pool não paginado: {s.NonPagedBytes / 1048576} MB (normal)"));

            bool ddr5 = s.MemType.EndsWith("DDR5");
            if (ddr5 && s.ConfiguredMts > 0 && s.ConfiguredMts <= 4800)
                r.Add((false, $"DDR5 a {s.ConfiguredMts} MT/s é a velocidade padrão (JEDEC): o perfil EXPO/XMP do pente " +
                              "provavelmente está desligado na BIOS."));
            else if (s.RatedMts > 0 && s.ConfiguredMts > 0 && s.ConfiguredMts < s.RatedMts)
                r.Add((false, $"Rodando a {s.ConfiguredMts} MT/s, mas o pente aceita {s.RatedMts}: ative EXPO/XMP na BIOS."));

            if (s.DimmCount == 1)
                r.Add((false, "Pente único = single channel, metade da largura de banda. Limpar a RAM resolve falta de " +
                              "capacidade, não as quedas de FPS mínimo (1% lows): para isso, um 2º pente idêntico (dual channel)."));
            else if (s.DimmCount > 1)
                r.Add((true, $"{s.DimmCount} pentes: dual channel"));

            long used = s.VisibleBytes - s.AvailableBytes;
            r.Add((true, $"Em uso agora: {used / (double)GB:F1} GB de {s.VisibleBytes / (double)GB:F1} GB. Referência: " +
                         "2 min depois de ligar, sem nada aberto, deve ficar abaixo de 4,5 GB; acima disso, corte a inicialização."));
            return r;
        }
    }
}
