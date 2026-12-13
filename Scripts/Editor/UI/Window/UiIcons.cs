using System;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// アイコン付きのボタン。アイコンは Unity 2022.3 の組み込みアイコン（Animation ウィンドウと同じ名前）を使い、
    /// 読めなければ文字の記号にする。補助の操作はアイコン＋ツールチップ（UI_UX_PLAN.md §4.9）。
    /// </summary>
    public static class UiIcons
    {
        public const string FirstFrame = "Animation.FirstKey";
        public const string PreviousKey = "Animation.PrevKey";
        public const string Play = "Animation.Play";
        public const string Pause = "PauseButton";
        public const string NextKey = "Animation.NextKey";
        public const string LastFrame = "Animation.LastKey";

        /// <summary>
        /// 組み込みアイコン（無ければ null）。名前は 2022.3 の UnityEditor に含まれるものだけを使う
        /// （IconContent は見つからないとログを出すため）。スキン（d_）の切り替えは IconContent が行う。
        /// </summary>
        public static Texture Find(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            try
            {
                return EditorGUIUtility.IconContent(name)?.image;
            }
            catch (Exception)
            {
                // 見つからないときは文字にする
                return null;
            }
        }

        /// <summary>ツールバーのボタン（アイコンがあればアイコン、無ければ fallback の文字）。</summary>
        public static ToolbarButton ToolbarButton(string icon, string fallback, string tooltip, Action onClick)
        {
            var b = new ToolbarButton(onClick) { tooltip = tooltip };
            SetIcon(b, icon, fallback);
            return b;
        }

        /// <summary>ボタンのアイコンを差し替える。</summary>
        public static void SetIcon(Button button, string icon, string fallback)
        {
            var image = button.Q<Image>("icon");
            var tex = Find(icon);
            if (tex == null)
            {
                if (image != null) image.RemoveFromHierarchy();
                button.text = fallback ?? string.Empty;
                return;
            }
            button.text = string.Empty;
            if (image == null)
            {
                image = new Image { name = "icon", scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
                image.style.width = 16;
                image.style.height = 16;
                button.Add(image);
            }
            image.image = tex;
        }
    }
}
