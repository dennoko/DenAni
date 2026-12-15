using System;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.Common.UI
{
    /// <summary>Features のパネルの共通の処理（WP5b。見た目は最小限）。</summary>
    public static class FeatureUi
    {
        /// <summary>
        /// Features のオペレーションの結果を実行し、エラー・警告・通知をパネルの通知に出す。実行したら true。
        /// （<see cref="FeatureOperationResult.Executed"/> も設定する。）
        /// </summary>
        public static bool Run(PanelContext context, FeatureOperationResult result)
        {
            if (context?.Session == null || result == null) return false;
            bool executed = FeatureOperations.Run(context.Session, result);
            Report(context, result);
            if (executed) context.RequestSample();
            return executed;
        }

        /// <summary>結果を通知する（エラー → 警告 → 通知の順に、最初のものを 1 つ）。</summary>
        public static void Report(PanelContext context, FeatureOperationResult result)
        {
            if (context == null || result == null) return;
            context.Notify(Describe(result));
        }

        /// <summary>結果の表示用の文（何も無ければ null）。</summary>
        public static string Describe(FeatureOperationResult result)
        {
            if (result == null) return null;
            if (!result.Success) return L10n.Format(result.ErrorKey, result.ErrorArgs);
            if (result.Warnings.Count > 0) return L10n.Get(result.Warnings[0]);
            if (result.Notices.Count > 0) return L10n.Get(result.Notices[0]);
            return null;
        }

        /// <summary>
        /// ドキュメントの拡張データ（設定）を置き換えるコマンドを実行する。内容（JSON）が同じなら何もしない。実行したら true。
        /// </summary>
        public static bool SetExtension(PanelContext context, string typeId, IDocumentExtension after)
        {
            var doc = context?.Document;
            if (doc == null || string.IsNullOrEmpty(typeId)) return false;
            var before = doc.GetExtension(typeId);
            if (before != null && after != null && before.ToJson() == after.ToJson()) return false;
            if (before == null && after == null) return false;
            bool executed = context.Execute(SetExtensionCommand.Create(doc, typeId, after));
            if (executed) context.RequestSample();
            return executed;
        }

        // ---- 入力欄 ----
        // ツールチップは "<labelKey>.tooltip" が登録されていれば自動で付ける（UI_UX_PLAN.md §4.9。文字列は FeaturesL10n）

        /// <summary>"&lt;labelKey&gt;.tooltip" の文字列（無ければ null）。</summary>
        public static string TooltipOf(string labelKey)
        {
            if (string.IsNullOrEmpty(labelKey)) return null;
            string key = labelKey + ".tooltip";
            return L10n.Contains(key) ? L10n.Get(key) : null;
        }

        public static Toggle Toggle(string labelKey, bool value, Action<bool> onChanged)
        {
            var t = new Toggle(L10n.Get(labelKey)) { value = value, tooltip = TooltipOf(labelKey) };
            t.RegisterValueChangedCallback(e => onChanged?.Invoke(e.newValue));
            return t;
        }

        /// <summary>確定（Enter / フォーカスを外す）で値を返す数値欄。</summary>
        public static FloatField Float(string labelKey, float value, Action<float> onChanged)
        {
            var f = new FloatField(L10n.Get(labelKey)) { value = value, isDelayed = true, tooltip = TooltipOf(labelKey) };
            f.RegisterValueChangedCallback(e => onChanged?.Invoke(e.newValue));
            return f;
        }

        /// <summary>確定（Enter / フォーカスを外す）で値を返す整数欄。</summary>
        public static IntegerField Int(string labelKey, int value, Action<int> onChanged)
        {
            var f = new IntegerField(L10n.Get(labelKey)) { value = value, isDelayed = true, tooltip = TooltipOf(labelKey) };
            f.RegisterValueChangedCallback(e => onChanged?.Invoke(e.newValue));
            return f;
        }

        public static Button Button(string labelKey, Action onClick) => new Button(onClick) { text = L10n.Get(labelKey), tooltip = TooltipOf(labelKey) };

        /// <summary>見出し。</summary>
        public static Label Header(string labelKey)
        {
            var l = new Label(L10n.Get(labelKey)) { tooltip = TooltipOf(labelKey) };
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.marginTop = 6;
            l.style.marginBottom = 2;
            return l;
        }

        /// <summary>横に並べる入れ物。</summary>
        public static VisualElement Row(params VisualElement[] children)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            foreach (var c in children) if (c != null) row.Add(c);
            return row;
        }

        /// <summary>説明やメッセージ（HelpBox）。</summary>
        public static HelpBox Help(string text, HelpBoxMessageType type = HelpBoxMessageType.Info) => new HelpBox(text ?? string.Empty, type);

        /// <summary>フレーム（整数）を秒に。</summary>
        public static float FrameToTime(IReadOnlyClipDocument doc, int frame) => doc != null ? FrameMath.FrameToTime(frame, doc.FrameRate) : 0f;

        /// <summary>秒をフレーム（最も近いフレーム）に。</summary>
        public static int TimeToFrame(IReadOnlyClipDocument doc, float time) => doc != null ? FrameMath.TimeToNearestFrame(time, doc.FrameRate) : 0;
    }
}
