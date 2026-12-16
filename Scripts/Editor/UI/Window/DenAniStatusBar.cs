using Dennokoworks.DenAni.Editor.UI.Extensibility;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// ウィンドウの下端のステータスバー。通知（しばらく優先）か、状態に応じた次の操作のヒント（<see cref="StatusHints"/>）を出す。
    /// </summary>
    internal sealed class DenAniStatusBar : Label
    {
        private string m_LastMessage;
        private double m_LastMessageTime = double.NegativeInfinity;

        public DenAniStatusBar()
        {
            name = "denani-status";
            style.height = 18;
            style.unityTextAlign = TextAnchor.MiddleLeft;
            style.paddingLeft = 4;
            style.borderTopWidth = 1;
            style.borderTopColor = UiColors.Separator;
            style.overflow = Overflow.Hidden;
        }

        /// <summary>短い通知を出す。</summary>
        public void Notify(string message)
        {
            m_LastMessage = message;
            m_LastMessageTime = EditorApplication.timeSinceStartup;
            text = message ?? string.Empty;
        }

        /// <summary>今の状態に合わせて、通知とヒントのどちらを出すかを決め直す。</summary>
        public void Refresh(PanelContext context)
        {
            string hint = StatusHints.GetHint(StatusHints.Capture(context?.Session, context?.Runtime));
            double age = EditorApplication.timeSinceStartup - m_LastMessageTime;
            text = StatusHints.Choose(m_LastMessage, age, hint);
        }
    }
}
