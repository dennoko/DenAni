using System;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Editor.Core.Session;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// バックアップブラウザの操作（P1-BAK-08）のうち、セッションのドキュメントに関わるもの。
    /// 復元は Undo の対象外（ファイルの操作）なので、コマンドにせず、ドキュメントを読み直して履歴を消す。
    /// </summary>
    public static class BackupOperations
    {
        /// <summary>
        /// バックアップを編集対象へ復元し（GUID は維持。直前の状態は BeforeRestore として残る）、セッションのドキュメントを読み直す。
        /// 仮ポーズは破棄する。失敗したら errorKey を返して false。
        /// </summary>
        public static bool RestoreToTarget(SessionRuntime runtime, BackupEntry entry, out string errorKey)
        {
            errorKey = null;
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            var session = runtime.Session;
            var clip = session.TargetClip;
            if (clip == null)
            {
                errorKey = "save.noTarget";
                return false;
            }
            try
            {
                if (!runtime.Backup.Restore(entry, clip, session.SessionId))
                {
                    errorKey = "backup.restoreFailed";
                    return false;
                }
                var read = ClipReader.Read(clip, session.Avatar?.Root);
                var doc = read.Document;
                doc.TargetGuid = session.Document.TargetGuid;
                doc.OriginGuid = session.Document.OriginGuid;
                session.Overrides.ClearAll();
                session.ReplaceDocument(doc, clearHistory: true, markSaved: true);
                runtime.RequestSample();
                return true;
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogException(e);
                errorKey = "backup.restoreFailed";
                return false;
            }
        }
    }
}
