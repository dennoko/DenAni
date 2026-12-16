using System;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// タイムラインの上に一時的に出す、数の入力欄（右クリックのメニューの「フレームを挿入…」などから）。
    /// Enter か「OK」で確定、Esc か「キャンセル」で閉じる。
    /// </summary>
    public sealed class InlinePrompt : VisualElement
    {
        private readonly Label m_Label;
        private readonly IntegerField m_Int;
        private readonly FloatField m_Float;
        private Action<int> m_OnInt;
        private Action<float> m_OnFloat;
        private int m_MinInt = int.MinValue;

        public InlinePrompt()
        {
            name = "timeline-prompt";
            style.flexDirection = FlexDirection.Row;
            style.alignItems = Align.Center;
            style.paddingLeft = 4;
            style.paddingTop = 2;
            style.paddingBottom = 2;
            style.backgroundColor = UiColors.PromptBackground;
            style.display = DisplayStyle.None;
            m_Label = new Label();
            m_Label.style.marginRight = 6;
            Add(m_Label);
            m_Int = new IntegerField { tooltip = UiText.Get("ui.prompt.value.tooltip") };
            m_Int.style.width = 60;
            Add(m_Int);
            m_Float = new FloatField { tooltip = UiText.Get("ui.prompt.value.tooltip") };
            m_Float.style.width = 60;
            Add(m_Float);
            Add(new Button(Confirm) { text = UiText.Get("ui.prompt.ok"), tooltip = UiText.Get("ui.prompt.ok.tooltip") });
            Add(new Button(Hide) { text = UiText.Get("ui.prompt.cancel"), tooltip = UiText.Get("ui.prompt.cancel.tooltip") });
            RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                {
                    Confirm();
                    e.StopPropagation();
                }
                else if (e.keyCode == KeyCode.Escape)
                {
                    Hide();
                    e.StopPropagation();
                }
            }, TrickleDown.TrickleDown);
        }

        /// <summary>表示中か。</summary>
        public bool IsOpen => style.display == DisplayStyle.Flex;

        /// <summary>整数を尋ねる（min 未満は min にする）。</summary>
        public void ShowInt(string label, int defaultValue, int min, Action<int> onOk)
        {
            m_Label.text = label;
            m_OnInt = onOk;
            m_OnFloat = null;
            m_MinInt = min;
            m_Int.style.display = DisplayStyle.Flex;
            m_Float.style.display = DisplayStyle.None;
            m_Int.SetValueWithoutNotify(defaultValue);
            style.display = DisplayStyle.Flex;
            m_Int.schedule.Execute(() => m_Int.Focus());
        }

        /// <summary>実数を尋ねる。</summary>
        public void ShowFloat(string label, float defaultValue, Action<float> onOk)
        {
            m_Label.text = label;
            m_OnFloat = onOk;
            m_OnInt = null;
            m_Int.style.display = DisplayStyle.None;
            m_Float.style.display = DisplayStyle.Flex;
            m_Float.SetValueWithoutNotify(defaultValue);
            style.display = DisplayStyle.Flex;
            m_Float.schedule.Execute(() => m_Float.Focus());
        }

        /// <summary>確定する（テストからも呼ぶ）。</summary>
        public void Confirm()
        {
            var onInt = m_OnInt;
            var onFloat = m_OnFloat;
            int iv = Math.Max(m_MinInt, m_Int.value);
            float fv = m_Float.value;
            Hide();
            onInt?.Invoke(iv);
            onFloat?.Invoke(fv);
        }

        public void Hide()
        {
            m_OnInt = null;
            m_OnFloat = null;
            style.display = DisplayStyle.None;
        }
    }
}
