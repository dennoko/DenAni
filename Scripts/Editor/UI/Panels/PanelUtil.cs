using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Panels
{
    /// <summary>パネルの共通の処理。</summary>
    public static class PanelUtil
    {
        /// <summary>チャンネルの今の値（仮ポーズ → トラックの評価（作業モードに従う。ブロッキングはステップ評価）→ fallback）。</summary>
        public static float CurrentValue(PanelContext context, ChannelId channel, float fallback = 0f)
        {
            var session = context?.Session;
            if (session == null) return fallback;
            if (session.Overrides.TryGetOverride(channel, out float v)) return v;
            if (session.CreateSampler().TryEvaluate(channel, context.CurrentTime, out v)) return v;
            return fallback;
        }

        /// <summary>
        /// スライダーをチャンネルにつなぐ（ARCHITECTURE.md §7.1 の連続操作）。
        /// 値が変わると toValues の結果を Interaction 層に書き、ポインタを離したとき（キーボードの入力ならすぐ）に
        /// <see cref="InteractionCommit"/> で確定する。表示はセッションの変化に合わせて getCurrent で更新する（操作中は更新しない）。
        /// </summary>
        public static void BindSlider(PanelContext context, Slider slider, Func<float> getCurrent, Func<float, IEnumerable<KeyValuePair<ChannelId, float>>> toValues)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            bool pointerDown = false;
            var proposed = new ChannelValues();
            void CommitSlider()
            {
                var session = context.Session;
                if (session == null) return;
                // ピンの移動も同じ Undo の単位にする
                using var record = session.Overrides.Record();
                if (session.Overrides.HasInteraction) PinActions.Follow(session, proposed);
                Commit(context);
            }
            slider.SetValueWithoutNotify(getCurrent());
            slider.RegisterCallback<PointerDownEvent>(_ => pointerDown = true, TrickleDown.TrickleDown);
            void Finish()
            {
                if (!pointerDown) return;
                pointerDown = false;
                CommitSlider();
            }
            slider.RegisterCallback<PointerUpEvent>(_ => Finish(), TrickleDown.TrickleDown);
            slider.RegisterCallback<PointerCaptureOutEvent>(_ => Finish(), TrickleDown.TrickleDown);
            slider.RegisterValueChangedCallback(e =>
            {
                var session = context.Session;
                if (session == null) return;
                proposed = new ChannelValues(toValues(e.newValue));
                PinActions.SetInteraction(session, proposed);
                if (!pointerDown) CommitSlider();
            });
            Action<PanelChange> onChanged = change =>
            {
                if (pointerDown) return;
                if ((change & (PanelChange.Document | PanelChange.Time | PanelChange.Overrides | PanelChange.WorkMode)) != 0)
                    slider.SetValueWithoutNotify(getCurrent());
            };
            context.Changed += onChanged;
            // 作り直しで外されたスライダー（選んだボーンのスライダーなど）は購読をやめる。付け直されたら購読し直す
            slider.RegisterCallback<DetachFromPanelEvent>(_ => context.Changed -= onChanged);
            slider.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                context.Changed -= onChanged;
                context.Changed += onChanged;
                if (!pointerDown) slider.SetValueWithoutNotify(getCurrent());
            });
        }

        /// <summary>ツールチップ付きのボタン。</summary>
        public static Button MakeButton(string text, string tooltip, Action onClick)
        {
            return new Button(onClick) { text = text, tooltip = tooltip };
        }

        /// <summary>Interaction 層を確定し、警告を通知する。</summary>
        public static OperationResult Commit(PanelContext context)
        {
            var session = context?.Session;
            if (session == null || !session.Overrides.HasInteraction) return null;
            var result = InteractionCommit.Complete(session, context.AutoKey);
            context.Report(result);
            return result;
        }

        /// <summary>値をまとめて Interaction に置いてすぐ確定する（ボタンの操作）。</summary>
        public static OperationResult SetAndCommit(PanelContext context, IEnumerable<KeyValuePair<ChannelId, float>> values)
        {
            var session = context?.Session;
            if (session == null) return null;
            session.Overrides.SetInteraction(values);
            return Commit(context);
        }

        /// <summary>見出し。</summary>
        public static Label Header(string text)
        {
            var l = new Label(text);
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
            foreach (var c in children) row.Add(c);
            return row;
        }

        /// <summary>チャンネルを 1 つの値にする。</summary>
        public static IEnumerable<KeyValuePair<ChannelId, float>> Single(ChannelId channel, float value)
        {
            yield return new KeyValuePair<ChannelId, float>(channel, value);
        }
    }
}
