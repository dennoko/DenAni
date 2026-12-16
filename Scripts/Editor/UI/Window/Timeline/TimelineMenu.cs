using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Viewport;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>タイムラインの右クリックのメニューの項目。</summary>
    public sealed class TimelineMenuItem
    {
        /// <summary>ローカライズのキー（テスト用）。</summary>
        public string Key;
        /// <summary>表示名。</summary>
        public string Label;
        public bool Enabled = true;
        public bool Separator;
        /// <summary>選んだときの処理（数を尋ねる項目は、尋ねたあとに実行する）。</summary>
        public Action Invoke;
    }

    /// <summary>
    /// タイムラインの右クリックのメニュー（UI_UX_PLAN.md §4.6）。ロジックは <see cref="TimelineCommands"/> にあり、ここは項目を並べるだけ。
    /// 数の要る項目（挿入、削除、伸縮）は askCount / askFactor で尋ねてから実行する（テストではすぐ値を返すものを渡す）。
    /// </summary>
    public static class TimelineMenu
    {
        public const string InsertKey = "ui.timeline.insertFrames";
        public const string DeleteKey = "ui.timeline.deleteFrames";
        public const string KeyHereKey = "ui.timeline.keyHere";
        public const string CopyFrameKey = "ui.timeline.copyFrame";
        public const string PasteFrameKey = "ui.timeline.pasteFrame";
        public const string PrevKeyKey = "ui.timeline.prevKey";
        public const string NextKeyKey = "ui.timeline.nextKey";
        public const string ScaleKey = "ui.timeline.scaleSelection";
        public const string ScalePlayheadKey = "ui.timeline.scalePlayhead";
        public const string CopyKey = "ui.keys.copy";
        public const string PasteKey = "ui.keys.paste";
        public const string DuplicateKey = "ui.keys.duplicate";
        public const string SnapKey = "ui.keys.snap";
        public const string ReverseKey = "ui.keys.reverse";
        public const string RepeatKey = "ui.keys.repeat";

        public const string EaseKey = "ui.ease.menu";

        private static void AddEaseItems(List<TimelineMenuItem> items, PanelContext context, bool enabled)
        {
            string root = UiText.Get(EaseKey) + "/";
            items.Add(new TimelineMenuItem
            {
                Key = EaseKey + ".none", Label = root + UiTextEase.PresetName(EasePresets.IdNone), Enabled = enabled,
                Invoke = () => KeyEditCommands.SetEaseSelected(context, KeyEase.None),
            });
            foreach (var preset in EasePresets.All)
            {
                var ease = preset.Ease;
                items.Add(new TimelineMenuItem
                {
                    Key = EaseKey + "." + preset.Id, Label = root + UiTextEase.PresetName(preset.Id), Enabled = enabled,
                    Invoke = () => KeyEditCommands.SetEaseSelected(context, ease),
                });
            }
        }

        /// <summary>frame（右クリックした位置）のメニューの項目。</summary>
        public static List<TimelineMenuItem> Build(PanelContext context, int frame,
            Action<string, Action<int>> askCount, Action<string, Action<float>> askFactor)
        {
            var items = new List<TimelineMenuItem>();
            var session = context?.Session;
            if (session == null) return items;
            frame = Math.Max(0, frame);
            items.Add(new TimelineMenuItem
            {
                Key = InsertKey,
                Label = UiText.Format(InsertKey, frame),
                Enabled = !context.IsEditingLayer,
                Invoke = () => askCount(InsertKey + ".prompt", n => TimelineCommands.InsertFrames(context, frame, n)),
            });
            items.Add(new TimelineMenuItem
            {
                Key = DeleteKey,
                Label = UiText.Format(DeleteKey, frame),
                Enabled = !context.IsEditingLayer,
                Invoke = () => askCount(DeleteKey + ".prompt", n => TimelineCommands.DeleteFrames(context, frame, n)),
            });
            items.Add(new TimelineMenuItem { Separator = true });
            items.Add(new TimelineMenuItem
            {
                Key = KeyHereKey,
                Label = UiText.Format(KeyHereKey, frame),
                Invoke = () => TimelineCommands.KeyAtFrame(context, frame),
            });
            items.Add(new TimelineMenuItem
            {
                Key = CopyFrameKey,
                Label = UiText.Format(CopyFrameKey, frame),
                Enabled = KeyEditCommands.KeysAtFrame(context.EditDocument, frame).Count > 0,
                Invoke = () => KeyEditCommands.CopyFrame(context, frame),
            });
            items.Add(new TimelineMenuItem
            {
                Key = PasteFrameKey,
                Label = UiText.Format(PasteFrameKey, frame),
                Enabled = context.Clipboard.Data != null,
                Invoke = () => KeyEditCommands.PasteAtFrame(context, frame),
            });
            var tracks = KeyNavigation.ResolveTargetTracks(session.Viewport);
            items.Add(new TimelineMenuItem
            {
                Key = PrevKeyKey,
                Label = UiText.Get(PrevKeyKey),
                Enabled = KeyNavigation.FindPreviousKeyFrame(context.EditDocument, session.Viewport.Time.CurrentFrame, tracks).HasValue,
                Invoke = () => TimelineCommands.JumpToKey(context, -1),
            });
            items.Add(new TimelineMenuItem
            {
                Key = NextKeyKey,
                Label = UiText.Get(NextKeyKey),
                Enabled = KeyNavigation.FindNextKeyFrame(context.EditDocument, session.Viewport.Time.CurrentFrame, tracks).HasValue,
                Invoke = () => TimelineCommands.JumpToKey(context, 1),
            });
            items.Add(new TimelineMenuItem { Separator = true });
            bool hasRange = TimelineCommands.TryGetSelectedKeyRange(context.EditDocument, session.Viewport.Selection, out int start, out _);
            items.Add(new TimelineMenuItem
            {
                Key = ScaleKey,
                Label = UiText.Get(ScaleKey),
                Enabled = hasRange,
                Invoke = () => askFactor(ScaleKey + ".prompt", f => TimelineCommands.ScaleSelectedKeys(context, start, f)),
            });
            int selected = KeyEditCommands.SelectedCount(context);
            items.Add(new TimelineMenuItem
            {
                Key = ScalePlayheadKey,
                Label = UiText.Get(ScalePlayheadKey),
                Enabled = selected > 0,
                Invoke = () => askFactor(ScalePlayheadKey + ".prompt", f => KeyEditCommands.ScaleAboutPlayhead(context, f)),
            });
            items.Add(new TimelineMenuItem { Separator = true });
            items.Add(new TimelineMenuItem { Key = CopyKey, Label = UiText.Get(CopyKey), Enabled = selected > 0, Invoke = () => KeyEditCommands.CopySelected(context) });
            items.Add(new TimelineMenuItem
            {
                Key = PasteKey, Label = UiText.Get(PasteKey), Enabled = context.Clipboard.Data != null,
                Invoke = () => KeyEditCommands.PasteAtPlayhead(context),
            });
            items.Add(new TimelineMenuItem
            {
                Key = DuplicateKey, Label = UiText.Get(DuplicateKey), Enabled = selected > 0,
                Invoke = () => askCount(DuplicateKey + ".prompt", n => KeyEditCommands.DuplicateSelected(context, n)),
            });
            items.Add(new TimelineMenuItem { Key = SnapKey, Label = UiText.Get(SnapKey), Enabled = selected > 0, Invoke = () => KeyEditCommands.SnapSelected(context) });
            items.Add(new TimelineMenuItem { Key = ReverseKey, Label = UiText.Get(ReverseKey), Enabled = selected >= 2, Invoke = () => KeyEditCommands.ReverseSelected(context) });
            items.Add(new TimelineMenuItem
            {
                Key = RepeatKey, Label = UiText.Get(RepeatKey), Enabled = selected >= 2,
                Invoke = () => askCount(RepeatKey + ".prompt", n => KeyEditCommands.RepeatSelected(context, n)),
            });
            // 緩急（イーズ。IM3）: 選んだキーの右の区間にプリセットを付ける。メニューの階層は "/" で表す
            items.Add(new TimelineMenuItem { Separator = true });
            AddEaseItems(items, context, selected > 0);
            return items;
        }
    }
}
