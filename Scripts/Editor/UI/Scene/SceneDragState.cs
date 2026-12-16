using System;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// Scene ビューのツールのドラッグ中かどうか（UI_UX_PLAN.md §4.4。Esc の優先順位: ドラッグの取り消し → 未登録の変更の破棄）。
    /// ツールはドラッグを始めたら <see cref="Begin"/>、確定か取り消しをしたら <see cref="End"/> を呼ぶ。
    /// Esc の処理（<see cref="DenAniShortcuts"/>）は <see cref="CancelActive"/> でドラッグを取り消す（先にキーを受けるため、ツールの OnSceneGUI に Esc が届かないことがある）。
    /// </summary>
    public static class SceneDragState
    {
        private static object s_Owner;
        private static Action s_Cancel;

        /// <summary>どれかのツールがドラッグ中か。</summary>
        public static bool IsDragging => s_Owner != null;

        /// <summary>ドラッグ中のツール（無ければ null）。</summary>
        public static object Owner => s_Owner;

        /// <summary>ドラッグの開始を登録する。cancel は Esc で取り消すときに呼ぶ処理（ツールの状態を戻し、Interaction を捨てる）。</summary>
        public static void Begin(object owner, Action cancel)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            s_Owner = owner;
            s_Cancel = cancel;
        }

        /// <summary>ドラッグの終わりを登録する（owner がドラッグ中のものでなければ何もしない）。</summary>
        public static void End(object owner)
        {
            if (owner == null || !ReferenceEquals(owner, s_Owner)) return;
            s_Owner = null;
            s_Cancel = null;
        }

        /// <summary>ドラッグ中なら取り消して true。ドラッグ中でなければ false。</summary>
        public static bool CancelActive()
        {
            if (s_Owner == null) return false;
            var cancel = s_Cancel;
            s_Owner = null;
            s_Cancel = null;
            try { cancel?.Invoke(); }
            catch (Exception e) { Debug.LogException(e); }
            if (GUIUtility.hotControl != 0) GUIUtility.hotControl = 0;
            return true;
        }

        /// <summary>状態を消す（テストやセッションの終了）。取り消しの処理は呼ばない。</summary>
        public static void Reset()
        {
            s_Owner = null;
            s_Cancel = null;
        }
    }
}
