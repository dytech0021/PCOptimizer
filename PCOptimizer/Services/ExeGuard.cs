using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace PCOptimizer.Services
{
    /// <summary>
    /// O app é um executável único: o .NET lê partes de dentro do .exe conforme
    /// precisa delas. Se o arquivo for movido, renomeado ou trocado com o app
    /// aberto, a próxima parte pedida falha com FileNotFoundException.
    /// </summary>
    public static class ExeGuard
    {
        private static FileStream? _hold;

        /// <summary>
        /// Segura o .exe enquanto o app roda: mover, renomear ou apagar passa a
        /// dar "arquivo em uso". Ler e abrir de novo continuam permitidos.
        /// </summary>
        public static void Hold()
        {
            try
            {
                if (_hold == null && Environment.ProcessPath is string exe)
                    _hold = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch (Exception ex) { Logger.Warn("Não consegui segurar o executável: " + ex.Message); }
        }

        /// <summary>
        /// Para o atualizador, antes da troca: carrega tudo que ainda falta ler
        /// do .exe atual e solta o arquivo.
        /// </summary>
        public static void PrepareForSwap()
        {
            LoadAllReferences();
            _hold?.Dispose();
            _hold = null;
        }

        private static void LoadAllReferences()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<Assembly>();
            queue.Enqueue(typeof(ExeGuard).Assembly);
            while (queue.TryDequeue(out var assembly))
                foreach (var name in assembly.GetReferencedAssemblies())
                {
                    if (name.Name == null || !seen.Add(name.Name)) continue;
                    try { queue.Enqueue(Assembly.Load(name)); }
                    catch { /* referência opcional que não vai no pacote */ }
                }
        }

        /// <summary>O erro é de uma parte do programa que não pôde ser lida?</summary>
        public static bool IsMissingProgramPart(Exception ex) =>
            ex is DllNotFoundException or BadImageFormatException or FileLoadException
            // Arquivo comum que não existe traz caminho; parte do programa, "Nome, Version=…"
            || ex is FileNotFoundException f
               && (string.IsNullOrEmpty(f.FileName) || f.FileName.Contains("Version=", StringComparison.Ordinal));
    }
}
