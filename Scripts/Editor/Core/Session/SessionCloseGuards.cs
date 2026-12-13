using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using UnityEngine;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Core.Session
{
    /// <summary>
    /// セッションを閉じる前（ユーザーが閉じる、別のクリップやアバターに切り替える）の警告（拡張ポイント。WP5b）。
    /// 例: レイヤーはセッション内だけなので、閉じると構造が失われる（Features のレイヤー）。
    /// 実装に <c>[DenAniExtension("id")]</c> を付け、引数なしのコンストラクタを用意すると、ExtensionRegistry が見つける。
    /// Core は実装を知らない（Features などが足す）。
    /// </summary>
    public interface ISessionCloseGuard
    {
        /// <summary>
        /// 閉じる前に知らせたいことのローカライズキー（無ければ空か null）。
        /// 呼ばれるのは確認を出す理由（<see cref="SessionCloseGuards.IsInteractive"/>）のときだけ。
        /// </summary>
        IEnumerable<string> GetWarnings(EditSession session, CloseReason reason);
    }

    /// <summary><see cref="ISessionCloseGuard"/> をまとめて実行し、必要ならユーザーに確認する。</summary>
    public static class SessionCloseGuards
    {
        public const string TitleKey = "dialog.closeWarning.title";
        public const string MessageKey = "dialog.closeWarning.message";

        /// <summary>
        /// 確認を出す理由か（ユーザーが閉じる、切り替える）。アバターが失われた、エディタの終了のときは確認しない
        /// （ライフサイクルのポリシーで未保存の確認をする理由と同じ）。
        /// </summary>
        public static bool IsInteractive(CloseReason reason) => LifecyclePolicyTable.Get(reason).ConfirmUnsaved;

        /// <summary>登録されたガードの警告のキー（重複なし、ガードの Order の順）。対話的でない理由なら空。</summary>
        public static List<string> Collect(EditSession session, CloseReason reason)
        {
            var result = new List<string>();
            if (session == null || !IsInteractive(reason)) return result;
            foreach (var guard in ExtensionRegistry.GetAll<ISessionCloseGuard>())
            {
                IEnumerable<string> keys;
                try { keys = guard.GetWarnings(session, reason); }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    continue;
                }
                if (keys == null) continue;
                foreach (var k in keys)
                    if (!string.IsNullOrEmpty(k) && !result.Contains(k)) result.Add(k);
            }
            return result;
        }

        /// <summary>
        /// 警告があればユーザーに確認する（1 回のダイアログにまとめる）。続けてよければ true。
        /// 警告が無ければ尋ねずに true。prompt が null ならエディタのダイアログ。
        /// </summary>
        public static bool Confirm(EditSession session, CloseReason reason, ISessionPrompt prompt)
        {
            var warnings = Collect(session, reason);
            if (warnings.Count == 0) return true;
            var lines = new List<string>(warnings.Count);
            foreach (var k in warnings) lines.Add(L10n.Get(k));
            return (prompt ?? DialogSessionPrompt.Instance).Confirm(TitleKey, MessageKey, string.Join("\n", lines));
        }
    }
}
