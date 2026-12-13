using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Extensions;

namespace Dennokoworks.DenAni.Editor.Features.Layers
{
    /// <summary>
    /// セッションを閉じる・クリップを切り替える前に、レイヤーがあれば「レイヤーの構造は失われる」と確認する（P2-LAY-05。WP5b）。
    /// Core の <see cref="ISessionCloseGuard"/> の実装（Core は Features を参照しない）。
    /// </summary>
    [DenAniExtension("features.layers.closeGuard", Order = 0)]
    public sealed class LayerCloseGuard : ISessionCloseGuard
    {
        public const string WarningKey = "layers.closeWarning";

        public IEnumerable<string> GetWarnings(EditSession session, CloseReason reason)
        {
            if (session != null && LayerOperations.HasLayers(session.Document)) yield return WarningKey;
        }
    }
}
