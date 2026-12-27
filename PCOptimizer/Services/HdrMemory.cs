using System;
using System.Collections.Generic;

namespace PCOptimizer.Services
{
    /// <summary>
    /// Lembra em quais telas o HDR estava ligado. É o que separa "esta pessoa usa
    /// HDR nesta tela" (não se mexe) de "o HDR ligou sozinho numa mudança de vídeo"
    /// (a correção automática desfaz).
    /// </summary>
    public sealed class HdrMemory
    {
        // Numa troca de telas o HDR pode apagar por alguns segundos e voltar:
        // dentro deste prazo a tela ainda conta como em HDR.
        private static readonly TimeSpan Blink = TimeSpan.FromSeconds(60);

        // Sem data = ligado; com data = visto apagado pela primeira vez então.
        private readonly Dictionary<string, DateTime?> _screens = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Anota como as telas estão agora. A que saiu da lista fica como estava.</summary>
        public void See(IEnumerable<(string Id, bool HdrOn)> screens, DateTime now)
        {
            lock (_screens)
                foreach (var (id, on) in screens)
                    if (on) _screens[id] = null;
                    else if (_screens.TryGetValue(id, out var since) && since == null) _screens[id] = now;
        }

        /// <summary>O estado de agora foi escolhido de propósito: apagado é apagado.</summary>
        public void Choose(IEnumerable<(string Id, bool HdrOn)> screens)
        {
            lock (_screens)
                foreach (var (id, on) in screens)
                    if (on) _screens[id] = null;
                    else _screens.Remove(id);
        }

        /// <summary>Esta tela já estava em HDR antes da mudança?</summary>
        public bool UsesHdr(string id, DateTime now)
        {
            lock (_screens)
                return _screens.TryGetValue(id, out var since) && (since == null || now - since < Blink);
        }
    }
}
