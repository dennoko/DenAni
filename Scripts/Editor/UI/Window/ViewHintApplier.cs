using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Viewport;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// コマンドの <see cref="ViewHint"/> の反映（Undo / Redo のとき、キーの選択だけを戻す）。
    /// 時刻のヒントは反映しない（フレームの移動は仮ポーズの破棄（P1-POSE-03）を起こすため）。
    /// </summary>
    public static class ViewHintApplier
    {
        /// <summary>ヒントのキーの選択を反映する（反映したら true）。ドキュメントに無いキーは除く。</summary>
        public static bool ApplySelection(SelectionState selection, Model.Document.IReadOnlyClipDocument document, DocumentChangeOrigin origin, ViewHint hint)
        {
            if (selection == null || document == null || hint == null) return false;
            if (origin != DocumentChangeOrigin.Undo && origin != DocumentChangeOrigin.Redo) return false;
            if (hint.SelectKeys == null || hint.SelectKeys.Count == 0) return false;
            var keys = new List<Model.Document.KeyRef>();
            foreach (var k in hint.SelectKeys)
                if (document.TryGetTrack(k.Track, out var t) && t.Curve.FindKeyIndex(k.Time) >= 0) keys.Add(k);
            if (keys.Count == 0) return false;
            selection.SetKeys(keys);
            return true;
        }
    }
}
