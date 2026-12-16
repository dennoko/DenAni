using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// 選んだキーの編集（コピー、貼り付け、複製、整列、反転、ループ複製、接線、移動）。ドープシート（<see cref="TimelineView"/>）とカーブビュー（<see cref="CurveView"/>）が共有する。
    /// ロジックは <see cref="KeyOperations"/> にあり、ここは選択の取得と、操作後の選び直し、通知だけを行う。どれも Undo 1 件。
    /// </summary>
    public static class KeyEditCommands
    {
        /// <summary>選んでいるキーの数。</summary>
        public static int SelectedCount(PanelContext context) => context?.Session?.Viewport.Selection.Keys.Count ?? 0;

        /// <summary>選んだキーをクリップボードへコピーする。コピーした数を返す（通知する）。</summary>
        public static int CopySelected(PanelContext context)
        {
            var session = context?.Session;
            if (session == null || session.Viewport.Selection.Keys.Count == 0) return 0;
            int n = context.Clipboard.Copy(LayerEditView.Document(session), new List<KeyRef>(session.Viewport.Selection.Keys));
            if (n > 0) context.Notify(UiText.Format("ui.keys.copied", n));
            return n;
        }

        /// <summary>frame にあるすべてのトラックのキー（選択や表示の絞り込みに関係なく）。</summary>
        public static List<KeyRef> KeysAtFrame(IReadOnlyClipDocument document, int frame)
        {
            var keys = new List<KeyRef>();
            if (document == null) return keys;
            float fps = document.FrameRate;
            float time = FrameMath.FrameToTime(frame, fps);
            foreach (var track in document.Tracks)
            {
                int i = track.Curve.FindKeyIndex(time, 0.5f / fps);
                if (i >= 0) keys.Add(new KeyRef(track.Id, track.Curve[i].Time));
            }
            return keys;
        }

        /// <summary>frame のキーをまとめてクリップボードへコピーする。キーが無ければクリップボードは変えない。コピーした数を返す。</summary>
        public static int CopyFrame(PanelContext context, int frame)
        {
            var session = context?.Session;
            if (session == null) return 0;
            var document = LayerEditView.Document(session);
            var keys = KeysAtFrame(document, frame);
            int n = keys.Count > 0 ? context.Clipboard.Copy(document, keys) : 0;
            context.Notify(n > 0 ? UiText.Format("ui.keys.frameCopied", frame, n) : UiText.Format("ui.keys.frameEmpty", frame));
            return n;
        }

        /// <summary>クリップボードのキーを再生ヘッドの位置へ貼り付け、貼ったキーを選ぶ。</summary>
        public static bool PasteAtPlayhead(PanelContext context) =>
            context?.Session != null && PasteAtFrame(context, context.Session.Viewport.Time.CurrentFrame);

        /// <summary>クリップボードのキーを frame へ貼り付け、貼ったキーを選ぶ。</summary>
        public static bool PasteAtFrame(PanelContext context, int frame)
        {
            var session = context?.Session;
            if (session == null) return false;
            var clip = context.Clipboard.Data;
            if (!context.RunEdit(KeyOperations.Paste(LayerEditView.Document(session), frame, clip))) return false;
            if (clip != null)
            {
                var doc = LayerEditView.Document(session);
                float fps = doc.FrameRate;
                float offset = FrameMath.FrameToTime(frame, fps);
                var pasted = new List<KeyRef>();
                foreach (var kv in clip.Keys)
                {
                    if (!doc.TryGetTrackByChannel(kv.Key, out var track)) continue;
                    foreach (var k in kv.Value)
                    {
                        float t = k.Time + offset;
                        if (Mathf.Abs(clip.FrameRate - fps) > 1e-4f) t = FrameMath.SnapToFrame(t, fps);
                        int i = track.Curve.FindKeyIndex(t, 0.5f / fps);
                        if (i >= 0) pasted.Add(new KeyRef(track.Id, track.Curve[i].Time));
                    }
                }
                if (pasted.Count > 0) session.Viewport.Selection.SetKeys(pasted);
            }
            context.RequestSample();
            return true;
        }

        /// <summary>複製の既定のずらし量（選んだキーの範囲の長さ。時刻が 1 つだけなら 1 フレーム）。</summary>
        public static int DefaultDuplicateOffset(PanelContext context)
        {
            var session = context?.Session;
            if (session != null && TimelineCommands.TryGetSelectedKeyRange(LayerEditView.Document(session), session.Viewport.Selection, out int start, out int end))
                return Mathf.Max(1, end - start);
            return 1;
        }

        /// <summary>選んだキーを deltaFrames だけずらして複製し、複製したキーを選ぶ。</summary>
        public static bool DuplicateSelected(PanelContext context, int deltaFrames)
        {
            var session = context?.Session;
            if (session == null || session.Viewport.Selection.Keys.Count == 0) return false;
            var keys = new List<KeyRef>(session.Viewport.Selection.Keys);
            if (!context.RunEdit(KeyOperations.Duplicate(LayerEditView.Document(session), keys, deltaFrames))) return false;
            ReselectShifted(session, keys, FrameMath.FrameToTime(deltaFrames, LayerEditView.Document(session).FrameRate));
            context.RequestSample();
            return true;
        }

        /// <summary>選んだキーを最も近いフレームへ整列する。</summary>
        public static bool SnapSelected(PanelContext context)
        {
            var session = context?.Session;
            if (session == null || session.Viewport.Selection.Keys.Count == 0) return false;
            var keys = new List<KeyRef>(session.Viewport.Selection.Keys);
            if (!context.RunEdit(KeyOperations.SnapToFrame(LayerEditView.Document(session), keys))) return false;
            var doc = LayerEditView.Document(session);
            float fps = doc.FrameRate;
            var snapped = new List<KeyRef>();
            foreach (var k in keys)
            {
                if (!doc.TryGetTrack(k.Track, out var track)) continue;
                int i = track.Curve.FindKeyIndex(FrameMath.SnapToFrame(k.Time, fps), 0.5f / fps);
                if (i >= 0) snapped.Add(new KeyRef(k.Track, track.Curve[i].Time));
            }
            session.Viewport.Selection.SetKeys(snapped);
            context.RequestSample();
            return true;
        }

        /// <summary>選んだキーの範囲を時間方向に反転する。</summary>
        public static bool ReverseSelected(PanelContext context)
        {
            var session = context?.Session;
            if (session == null || session.Viewport.Selection.Keys.Count < 2) return false;
            var keys = new List<KeyRef>(session.Viewport.Selection.Keys);
            var doc = LayerEditView.Document(session);
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var k in keys) { min = Mathf.Min(min, k.Time); max = Mathf.Max(max, k.Time); }
            if (!context.RunEdit(KeyOperations.Reverse(doc, keys))) return false;
            doc = LayerEditView.Document(session);
            float fps = doc.FrameRate;
            float sum = min + max;
            var moved = new List<KeyRef>();
            foreach (var k in keys)
            {
                if (!doc.TryGetTrack(k.Track, out var track)) continue;
                int i = track.Curve.FindKeyIndex(sum - k.Time, 0.5f / fps);
                if (i >= 0) moved.Add(new KeyRef(k.Track, track.Curve[i].Time));
            }
            session.Viewport.Selection.SetKeys(moved);
            context.RequestSample();
            return true;
        }

        /// <summary>選んだキーの範囲を count 回繰り返して貼り、全体（元とコピー）を選ぶ。</summary>
        public static bool RepeatSelected(PanelContext context, int count)
        {
            var session = context?.Session;
            if (session == null || session.Viewport.Selection.Keys.Count == 0) return false;
            var keys = new List<KeyRef>(session.Viewport.Selection.Keys);
            var doc = LayerEditView.Document(session);
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var k in keys) { min = Mathf.Min(min, k.Time); max = Mathf.Max(max, k.Time); }
            if (!context.RunEdit(KeyOperations.Repeat(doc, keys, count))) return false;
            doc = LayerEditView.Document(session);
            float fps = doc.FrameRate;
            float period = max - min;
            var all = new List<KeyRef>(keys);
            for (int n = 1; n <= count; n++)
            {
                foreach (var k in keys)
                {
                    if (!doc.TryGetTrack(k.Track, out var track)) continue;
                    int i = track.Curve.FindKeyIndex(k.Time + period * n, 0.5f / fps);
                    if (i >= 0) all.Add(new KeyRef(k.Track, track.Curve[i].Time));
                }
            }
            session.Viewport.Selection.SetKeys(all);
            context.RequestSample();
            return true;
        }

        /// <summary>選んだキーを再生ヘッドを支点に factor 倍に伸縮する。</summary>
        public static bool ScaleAboutPlayhead(PanelContext context, float factor)
        {
            var session = context?.Session;
            if (session == null) return false;
            return TimelineCommands.ScaleSelectedKeys(context, session.Viewport.Time.CurrentFrame, factor);
        }

        /// <summary>選んだキーを削除する。</summary>
        public static bool DeleteSelected(PanelContext context)
        {
            var session = context?.Session;
            if (session == null || session.Viewport.Selection.Keys.Count == 0) return false;
            var keys = new List<KeyRef>(session.Viewport.Selection.Keys);
            if (!context.RunEdit(KeyOperations.Delete(LayerEditView.Document(session), keys))) return false;
            session.Viewport.Selection.ClearKeys();
            context.RequestSample();
            return true;
        }

        /// <summary>選んだキーを時間（フレーム）と値（トラックの値の差）で動かし、動かしたキーを選び直す。</summary>
        public static bool MoveSelectedWithValue(PanelContext context, int deltaFrames, float deltaValue)
        {
            var session = context?.Session;
            if (session == null || (deltaFrames == 0 && deltaValue == 0f)) return false;
            var keys = new List<KeyRef>(session.Viewport.Selection.Keys);
            if (keys.Count == 0) return false;
            var doc = LayerEditView.Document(session);
            if (!context.RunEdit(KeyOperations.MoveWithValue(doc, keys, deltaFrames, deltaValue))) return false;
            doc = LayerEditView.Document(session);
            float fps = doc.FrameRate;
            float dt = FrameMath.FrameToTime(deltaFrames, fps);
            var moved = new List<KeyRef>();
            foreach (var k in keys)
            {
                if (!doc.TryGetTrack(k.Track, out var track)) continue;
                int i = track.Curve.FindKeyIndex(k.Time + dt, 0.5f / fps);
                if (i >= 0) moved.Add(new KeyRef(k.Track, track.Curve[i].Time));
            }
            session.Viewport.Selection.SetKeys(moved);
            context.RequestSample();
            return true;
        }

        /// <summary>選んだキーの接線モードを設定する（左右とも）。</summary>
        public static bool SetTangentMode(PanelContext context, TangentMode mode, TangentSide side = TangentSide.Both)
        {
            var session = context?.Session;
            if (session == null || session.Viewport.Selection.Keys.Count == 0) return false;
            bool ok = context.RunEdit(KeyOperations.SetTangentMode(LayerEditView.Document(session), new List<KeyRef>(session.Viewport.Selection.Keys), mode, side));
            if (ok) context.RequestSample();
            return ok;
        }

        /// <summary>選んだキーの右側の区間のイーズ（緩急。IM3）を設定する。<see cref="KeyEase.None"/> で解除。</summary>
        public static bool SetEaseSelected(PanelContext context, KeyEase ease, string interactionId = null)
        {
            var session = context?.Session;
            if (session == null || session.Viewport.Selection.Keys.Count == 0) return false;
            bool ok = context.RunEdit(KeyOperations.SetEase(LayerEditView.Document(session), new List<KeyRef>(session.Viewport.Selection.Keys), ease, interactionId));
            if (ok) context.RequestSample();
            return ok;
        }

        /// <summary>選んだキーの Broken（左右の接線を別々にする）を設定する。</summary>
        public static bool SetBroken(PanelContext context, bool broken)
        {
            var session = context?.Session;
            if (session == null || session.Viewport.Selection.Keys.Count == 0) return false;
            bool ok = context.RunEdit(KeyOperations.SetBroken(LayerEditView.Document(session), new List<KeyRef>(session.Viewport.Selection.Keys), broken));
            if (ok) context.RequestSample();
            return ok;
        }

        /// <summary>選んだキーの値と時刻を設定する（先頭の 1 つ）。</summary>
        public static bool SetKeyValue(PanelContext context, KeyRef key, float value, int? frame)
        {
            var session = context?.Session;
            if (session == null) return false;
            var doc = LayerEditView.Document(session);
            if (!context.RunEdit(KeyOperations.SetKeyValue(doc, key, value, frame))) return false;
            doc = LayerEditView.Document(session);
            if (frame.HasValue && doc.TryGetTrack(key.Track, out var track))
            {
                float fps = doc.FrameRate;
                int i = track.Curve.FindKeyIndex(FrameMath.FrameToTime(frame.Value, fps), 0.5f / fps);
                if (i >= 0) session.Viewport.Selection.SetKeys(new[] { new KeyRef(key.Track, track.Curve[i].Time) });
            }
            context.RequestSample();
            return true;
        }

        private static void ReselectShifted(Core.Session.EditSession session, List<KeyRef> keys, float dt)
        {
            var doc = LayerEditView.Document(session);
            float fps = doc.FrameRate;
            var result = new List<KeyRef>();
            foreach (var k in keys)
            {
                if (!doc.TryGetTrack(k.Track, out var track)) continue;
                int i = track.Curve.FindKeyIndex(k.Time + dt, 0.5f / fps);
                if (i >= 0) result.Add(new KeyRef(k.Track, track.Curve[i].Time));
            }
            if (result.Count > 0) session.Viewport.Selection.SetKeys(result);
        }
    }

    /// <summary>
    /// キーの編集のショートカット（Ctrl+C / Ctrl+V / Ctrl+D、Delete）を、フォーカスのある要素にだけ付ける。
    /// Scene のポーズのコピー（UI_UX_PLAN.md §7.1）とは、フォーカスの場所で振り分ける（Scene のショートカットはウィンドウ内では効かない）。
    /// KeyDown と、Unity の Edit メニューのコマンド（Copy / Paste / Duplicate）の両方を受け、同じ操作で二重に実行しない。
    /// </summary>
    public static class KeyEditShortcuts
    {
        private const double DedupeSeconds = 0.15;

        /// <summary>host に付ける。requestDuplicate は「何フレームずらすか」を尋ねてから複製する処理（ホストが入力欄を持つ）。</summary>
        public static void Attach(VisualElement host, PanelContext context, Action requestDuplicate)
        {
            double last = -1;
            bool Fresh()
            {
                double now = EditorApplication.timeSinceStartup;
                if (now - last < DedupeSeconds) return false;
                last = now;
                return true;
            }
            void Copy() { if (Fresh()) KeyEditCommands.CopySelected(context); }
            void Paste() { if (Fresh()) KeyEditCommands.PasteAtPlayhead(context); }
            void Dup() { if (Fresh()) requestDuplicate?.Invoke(); }

            host.RegisterCallback<KeyDownEvent>(e =>
            {
                if (!(e.actionKey || e.ctrlKey) || e.altKey) return;
                switch (e.keyCode)
                {
                    case KeyCode.C: Copy(); break;
                    case KeyCode.V: Paste(); break;
                    case KeyCode.D: Dup(); break;
                    default: return;
                }
                e.StopPropagation();
            });
            host.RegisterCallback<ValidateCommandEvent>(e =>
            {
                if (e.commandName == "Copy" || e.commandName == "Paste" || e.commandName == "Duplicate") e.StopPropagation();
            });
            host.RegisterCallback<ExecuteCommandEvent>(e =>
            {
                switch (e.commandName)
                {
                    case "Copy": Copy(); break;
                    case "Paste": Paste(); break;
                    case "Duplicate": Dup(); break;
                    default: return;
                }
                e.StopPropagation();
            });
        }
    }
}
