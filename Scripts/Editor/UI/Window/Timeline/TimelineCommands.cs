using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>タイムラインとトランスポートの共通の操作。</summary>
    public static class TimelineCommands
    {
        /// <summary>
        /// キー登録の入口（K / Shift+K / HUD の「キー登録」。<see cref="KeyPoseOperation.Run"/>）。
        /// scope が <see cref="KeyScope.Default"/> なら作業モードで範囲を決める（ブロッキングは全身、仕上げは変更したチャンネル → 選択 → 全身）。
        /// 1 回で Undo 1 件。キーを打った（または同じ値のキーが既にあった）ら true。エラーと警告は通知する。
        /// </summary>
        public static bool Key(PanelContext context, KeyScope scope = KeyScope.Default)
        {
            var session = context?.Session;
            if (session == null) return false;
            if (context.IsEditingLayer) return KeyToLayer(context);
            var result = KeyPoseOperation.Run(session, scope);
            context.Report(result);
            context.RequestSample();
            return result.Success && result.Command != null;
        }

        /// <summary>
        /// レイヤー編集中のキー登録（IM11）。仮ポーズがあればそれを、無ければ選んだトラックの今の値を、編集中のレイヤーの現在フレームのキーにする。
        /// 値はレイヤー自身の値としてそのまま書く（Additive やウェイト 1 未満では合成後の見た目と一致しないので注意を通知する）。
        /// </summary>
        private static bool KeyToLayer(PanelContext context)
        {
            var session = context.Session;
            var target = LayerEditView.TargetOf(session);
            if (target == null || target.IsBase) return false;
            float time = context.CurrentTime;
            var values = new ChannelValues();
            foreach (var kv in session.Overrides.GetEffectiveOverrides()) values.Set(kv.Key, kv.Value);
            if (values.Count == 0)
            {
                var doc = context.EditDocument;
                foreach (var id in session.Viewport.Selection.Tracks)
                    if (doc.TryGetTrack(id, out var t) && t.Curve.Count > 0 && !EditLayerTargets.IsWeightChannel(t.Channel)) values.Set(t.Channel, t.Curve.Evaluate(time));
            }
            if (values.Count == 0) return false;
            bool ok = context.Run(target.SetKeys(values, time), removePending: true);
            if (ok)
            {
                foreach (var l in target.Layers)
                    if (l.Id == target.ActiveLayerId && (l.Additive || l.Weight < 1f || l.HasWeightCurve)) context.Notify(UiText.Get("ui.timeline.layer.nonOverrideWarning"));
            }
            context.RequestSample();
            return ok;
        }

        /// <summary>
        /// frame へ移ってからキーを登録する（右クリックの「ここへキー登録」）。
        /// フレームの移動で仮ポーズは設定に従って破棄されることがある（P1-POSE-03。Undo で戻せる）。
        /// </summary>
        public static bool KeyAtFrame(PanelContext context, int frame)
        {
            var session = context?.Session;
            if (session == null) return false;
            session.Viewport.Time.SetFrame(Mathf.Max(0, frame));
            return Key(context);
        }

        /// <summary>
        /// 未登録の変更（Pending）を破棄する（Undo 1 件で戻せる）。「未登録の変更を破棄しました（Ctrl+Z で戻せます）」を通知する。破棄したら true。
        /// </summary>
        public static bool DiscardPending(PanelContext context)
        {
            var session = context?.Session;
            if (session == null) return false;
            OperationResult result;
            if (context.Runtime != null && ReferenceEquals(context.Runtime.Session, session)) result = context.Runtime.DiscardPending();
            else
            {
                result = DiscardPendingOperation.Run(session);
                if (result.Executed) context.Report(result);
            }
            context.RequestSample();
            return result.Executed;
        }

        /// <summary>
        /// 選択したトラックの今の値（仮ポーズを含む。評価は作業モードに従う）を現在フレームにキーとして登録する。
        /// 新しい入口は <see cref="Key"/>（範囲 <see cref="KeyScope.Selection"/> がこれに近い）。互換のために残す。
        /// </summary>
        public static bool KeySelectedTracks(PanelContext context)
        {
            var session = context?.Session;
            if (session == null) return false;
            var values = new ChannelValues();
            float time = context.CurrentTime;
            var sampler = session.CreateSampler();
            foreach (var id in session.Viewport.Selection.Tracks)
            {
                if (!session.Document.TryGetTrack(id, out var track) || track.Passthrough) continue;
                if (session.Overrides.TryGetOverride(track.Channel, out float v)) values.Set(track.Channel, v);
                else if (sampler.TryEvaluate(track.Channel, time, out v)) values.Set(track.Channel, v);
            }
            if (values.Count == 0) return false;
            return context.Run(CommitOverridesOperation.Build(session.Document, values, context.CurrentFrame), removePending: true);
        }

        /// <summary>仮ポーズを現在フレームにキーとして登録する（<see cref="Key"/> の <see cref="KeyScope.Changed"/> と同じ範囲。互換のために残す）。</summary>
        public static bool KeyPending(PanelContext context)
        {
            var session = context?.Session;
            if (session == null || session.Overrides.IsEmpty) return false;
            var result = CommitOverridesOperation.Run(session);
            context.Report(result);
            return result.Executed;
        }

        /// <summary>現在フレームを delta だけ動かす。</summary>
        public static void StepFrame(PanelContext context, int delta)
        {
            var session = context?.Session;
            if (session == null) return;
            session.Viewport.Time.SetFrame(Mathf.Max(0, session.Viewport.Time.CurrentFrame + delta));
        }

        /// <summary>前（direction &lt; 0）/ 次のキーへ（対象は <see cref="KeyNavigation.ResolveTargetTracks(ViewportState)"/>）。移動したら true。</summary>
        public static bool JumpToKey(PanelContext context, int direction)
        {
            var session = context?.Session;
            if (session == null || direction == 0) return false;
            var tracks = KeyNavigation.ResolveTargetTracks(session.Viewport);
            int frame = session.Viewport.Time.CurrentFrame;
            var target = direction < 0
                ? KeyNavigation.FindPreviousKeyFrame(context.EditDocument, frame, tracks)
                : KeyNavigation.FindNextKeyFrame(context.EditDocument, frame, tracks);
            if (!target.HasValue) return false;
            session.Viewport.Time.SetFrame(target.Value);
            return true;
        }

        /// <summary>前後のキーの中間フレームへ（/）。移動したら true。</summary>
        public static bool JumpToMiddle(PanelContext context)
        {
            var session = context?.Session;
            if (session == null) return false;
            var tracks = KeyNavigation.ResolveTargetTracks(session.Viewport);
            var target = KeyNavigation.FindMiddleFrame(context.EditDocument, session.Viewport.Time.CurrentFrame, tracks);
            if (!target.HasValue) return false;
            session.Viewport.Time.SetFrame(target.Value);
            return true;
        }

        /// <summary>atFrame（含む）以降のキーを count フレーム後ろへずらす（<see cref="InsertFramesOperation"/>。Undo 1 件）。</summary>
        public static bool InsertFrames(PanelContext context, int atFrame, int count)
        {
            var session = context?.Session;
            if (session == null || count <= 0 || context.IsEditingLayer) return false;
            bool ok = context.Run(InsertFramesOperation.Build(session.Document, Mathf.Max(0, atFrame), count));
            context.RequestSample();
            return ok;
        }

        /// <summary>[startFrame, startFrame + count) のキーを消して後ろを詰める（<see cref="DeleteFramesOperation"/>。Undo 1 件）。</summary>
        public static bool DeleteFrames(PanelContext context, int startFrame, int count)
        {
            var session = context?.Session;
            if (session == null || count <= 0 || context.IsEditingLayer) return false;
            bool ok = context.Run(DeleteFramesOperation.Build(session.Document, Mathf.Max(0, startFrame), count));
            session.Viewport.Selection.PruneMissing(session.Document);
            context.RequestSample();
            return ok;
        }

        /// <summary>
        /// ポーズの列を動かす（まとめ行・グループの行のドラッグ。<see cref="MovePoseColumnOperation"/>。Undo 1 件）。
        /// 動かしたあとは、移動先の列のキーを選ぶ。
        /// </summary>
        public static bool MovePoseColumn(PanelContext context, int fromFrame, int toFrame, IReadOnlyList<TrackId> tracks = null)
        {
            var session = context?.Session;
            if (session == null) return false;
            var doc = context.EditDocument;
            bool ok = context.RunEdit(MovePoseColumnOperation.Build(doc, fromFrame, toFrame, tracks));
            doc = context.EditDocument;
            if (ok)
            {
                var keys = new List<KeyRef>();
                var members = new List<TrackId>();
                if (tracks != null && tracks.Count > 0) members.AddRange(tracks);
                else foreach (var t in doc.Tracks) members.Add(t.Id);
                TimelineRowKeys.CollectKeysAt(doc, members, FrameMath.FrameToTime(toFrame, doc.FrameRate), 0.5f / doc.FrameRate, keys);
                session.Viewport.Selection.SetKeys(keys);
            }
            else session.Viewport.Selection.PruneMissing(doc);
            context.RequestSample();
            return ok;
        }

        /// <summary>選んだキーを delta フレーム動かす（<see cref="KeyOperations.Move"/>）。動かしたキーを選び直す。</summary>
        public static bool MoveSelectedKeys(PanelContext context, int delta)
        {
            var session = context?.Session;
            if (session == null || delta == 0) return false;
            var keys = new List<KeyRef>(session.Viewport.Selection.Keys);
            if (keys.Count == 0) return false;
            var result = KeyOperations.Move(context.EditDocument, keys, delta);
            if (!context.RunEdit(result)) return false;
            var doc = context.EditDocument;
            float fps = doc.FrameRate;
            var moved = new List<KeyRef>();
            foreach (var k in keys)
            {
                if (!doc.TryGetTrack(k.Track, out var track)) continue;
                int i = track.Curve.FindKeyIndex(k.Time + delta / fps, 0.5f / fps);
                if (i >= 0) moved.Add(new KeyRef(k.Track, track.Curve[i].Time));
            }
            session.Viewport.Selection.SetKeys(moved);
            context.RequestSample();
            return true;
        }

        /// <summary>
        /// members の time の列のキーが全部選ばれていて、選択にそれ以外のキーが無いか
        /// （まとめ行・グループの行のドラッグをポーズの列の移動として扱う条件）。
        /// </summary>
        public static bool IsWholeColumnSelected(IReadOnlyClipDocument document, IReadOnlyList<TrackId> members, float time, SelectionState selection)
        {
            if (document == null || members == null || selection == null) return false;
            var column = new List<KeyRef>();
            TimelineRowKeys.CollectKeysAt(document, members, time, Curve.DefaultTimeTolerance, column);
            if (column.Count == 0 || column.Count != selection.Keys.Count) return false;
            foreach (var k in column) if (!selection.IsKeySelected(k)) return false;
            return true;
        }

        /// <summary>選んだキーのフレームの範囲（2 フレーム以上に広がっているときだけ true）。</summary>
        public static bool TryGetSelectedKeyRange(IReadOnlyClipDocument document, SelectionState selection, out int start, out int end)
        {
            start = int.MaxValue;
            end = int.MinValue;
            if (document == null || selection == null || selection.Keys.Count < 2) return false;
            float fps = document.FrameRate;
            foreach (var k in selection.Keys)
            {
                int f = FrameMath.TimeToNearestFrame(k.Time, fps);
                if (f < start) start = f;
                if (f > end) end = f;
            }
            return end > start;
        }

        /// <summary>
        /// 範囲 [start, end] の端をドラッグして newFrame に動かしたときの倍率（dragEnd なら終わりの端を、そうでなければ始まりの端を動かす。
        /// 支点は反対の端）。範囲が潰れるなら 0。
        /// </summary>
        public static float ComputeStretchFactor(int start, int end, bool dragEnd, int newFrame)
        {
            int oldSpan = end - start;
            if (oldSpan <= 0) return 1f;
            int newSpan = dragEnd ? newFrame - start : end - newFrame;
            if (newSpan <= 0) return 0f;
            return newSpan / (float)oldSpan;
        }

        /// <summary>選んだキーを pivotFrame を支点に factor 倍に伸縮する（<see cref="KeyOperations.Scale"/>。Undo 1 件）。伸縮したキーを選び直す。</summary>
        public static bool ScaleSelectedKeys(PanelContext context, int pivotFrame, float factor)
        {
            var session = context?.Session;
            if (session == null) return false;
            var keys = new List<KeyRef>(session.Viewport.Selection.Keys);
            if (keys.Count == 0) return false;
            var doc = context.EditDocument;
            if (!context.RunEdit(KeyOperations.Scale(doc, keys, pivotFrame, factor))) return false;
            doc = context.EditDocument;
            float fps = doc.FrameRate;
            float pivot = FrameMath.FrameToTime(pivotFrame, fps);
            var scaled = new List<KeyRef>();
            foreach (var k in keys)
            {
                if (!doc.TryGetTrack(k.Track, out var track)) continue;
                float t = FrameMath.SnapToFrame(pivot + (k.Time - pivot) * factor, fps);
                int i = track.Curve.FindKeyIndex(t, 0.5f / fps);
                if (i >= 0)
                {
                    var r = new KeyRef(k.Track, track.Curve[i].Time);
                    if (!scaled.Contains(r)) scaled.Add(r);
                }
            }
            session.Viewport.Selection.SetKeys(scaled);
            context.RequestSample();
            return true;
        }
    }
}
