using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace PCOptimizer.Services
{
    /// <summary>
    /// Preserva o HDR quando é o próprio app que muda as telas. Trocar de tela ou de
    /// resolução faz o Windows reaplicar a configuração, o que pode derrubar o HDR —
    /// às vezes só segundos depois, quando o monitor termina de ressincronizar.
    ///
    /// Uso: <see cref="Start"/> antes de mudar, <see cref="RestoreAsync"/> depois.
    /// </summary>
    public sealed class HdrKeeper
    {
        private static HdrKeeper? _active;

        private readonly HashSet<string> _wanted;
        private readonly long _startedAt = Environment.TickCount64;

        private HdrKeeper(HashSet<string> wanted) => _wanted = wanted;

        /// <summary>Anota as telas em HDR e cala a correção automática de cor.</summary>
        public static HdrKeeper Start()
        {
            RemoteAccessService.SuppressAutoFixFor(30);
            var wanted = HdrService.GetAllHdrInfo().Where(h => h.IsEnabled).Select(h => h.Id)
                                   .ToHashSet(StringComparer.OrdinalIgnoreCase);
            // Mudança em cima de outra (desfazer o "Só esta"): o que a primeira ainda
            // estava cuidando continua valendo, mesmo apagado neste instante.
            if (_active is { } before && Environment.TickCount64 - before._startedAt < 40_000)
                wanted.UnionWith(before._wanted);
            return _active = new HdrKeeper(wanted);
        }

        /// <summary>O usuário escolheu outro estado de HDR: para de devolver o anterior.</summary>
        public static void Release() => _active = null;

        /// <summary>
        /// Espera o vídeo assentar e religa o HDR que a mudança derrubou. Segue de olho
        /// por mais alguns segundos, em segundo plano; se precisar religar nessa fase,
        /// chama <paramref name="restoredLate"/>.
        /// </summary>
        public async Task RestoreAsync(Action? restoredLate = null)
        {
            await Task.Delay(1500);
            if (await TurnBackOnAsync()) await Task.Delay(1200);
            _ = WatchAsync(restoredLate);
        }

        private async Task WatchAsync(Action? restoredLate)
        {
            try
            {
                // Duas vezes no máximo: se apagar de novo, alguém está desligando de propósito.
                for (int check = 0, restored = 0; check < 6 && restored < 2 && _active == this; check++)
                {
                    await Task.Delay(1500);
                    if (!await TurnBackOnAsync()) continue;
                    restored++;
                    restoredLate?.Invoke();
                }
                if (_active == this) _active = null;
                await Task.Run(RemoteAccessService.HdrChosen);
            }
            catch (Exception ex) { Logger.Error(ex, "HdrKeeper"); }
        }

        private Task<bool> TurnBackOnAsync() => Task.Run(async () =>
        {
            bool any = false;
            foreach (var h in HdrService.GetAllHdrInfo())
            {
                if (_active != this || h.IsEnabled || !h.IsSupported || !_wanted.Contains(h.Id)) continue;
                bool ok = await HdrService.SetHdrEnabledVerifiedAsync(
                    h.AdapterIdLow, h.AdapterIdHigh, h.TargetId, true);
                Logger.Info($"HDR: a troca de telas desligou o de {h.FriendlyName} — " +
                            (ok ? "religado" : "não consegui religar"));
                any |= ok;
            }
            return any;
        });
    }
}
