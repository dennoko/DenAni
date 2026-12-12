using System;
using System.IO;
using Dennokoworks.DenAni.Model.Compilation;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.ClipIO
{
    /// <summary>書き込みの結果。</summary>
    public sealed class ClipWriteResult
    {
        public bool Success { get; internal set; }
        /// <summary>失敗の理由のローカライズキー。</summary>
        public string ErrorKey { get; internal set; }
        /// <summary>失敗の詳細（例外のメッセージなど）。</summary>
        public string ErrorDetail { get; internal set; }
        /// <summary>差分で書き込んだか（false なら全体を同期した）。</summary>
        public bool WasDiff { get; internal set; }
        public ApplyResult Applied { get; internal set; }

        internal static ClipWriteResult Fail(string key, string detail = null) => new ClipWriteResult { Success = false, ErrorKey = key, ErrorDetail = detail };
    }

    /// <summary>
    /// 上書き保存（ARCHITECTURE.md §9.2）。前回書き込んだ CompiledClip との差分だけを CompiledClipApplier で書き、
    /// SetDirty → SaveAssetIfDirty を呼ぶ。前回が無い（ドメインリロードの後や対象が変わったとき）は全体を同期する。
    /// 書き込み前の開始時バックアップの確認は呼び出し側（SessionSaver）が行う。
    /// </summary>
    public sealed class ClipWriter
    {
        public const string NotWritableKey = "save.notWritable";
        public const string FailedKey = "save.failed";

        private CompiledClip m_LastWritten;
        private string m_LastTargetGuid;

        /// <summary>前回書き込んだ内容（差分の基準）。</summary>
        public CompiledClip LastWritten => m_LastWritten;

        /// <summary>差分の基準を捨てる（次は全体を同期する）。</summary>
        public void Reset()
        {
            m_LastWritten = null;
            m_LastTargetGuid = null;
        }

        /// <summary>compiled を target に書き込む。例外は外に出さず、結果で返す。</summary>
        public ClipWriteResult Write(AnimationClip target, CompiledClip compiled)
        {
            if (target == null) return ClipWriteResult.Fail(NotWritableKey, "target is null");
            if (compiled == null) throw new ArgumentNullException(nameof(compiled));
            if (!IsWritable(target, out var reasonKey)) return ClipWriteResult.Fail(reasonKey);

            var path = AssetDatabase.GetAssetPath(target);
            var guid = AssetDatabase.AssetPathToGUID(path);
            bool diff = m_LastWritten != null && m_LastTargetGuid == guid;
            try
            {
                var applied = diff ? CompiledClipApplier.WriteDiff(target, compiled, m_LastWritten) : CompiledClipApplier.WriteFull(target, compiled);
                EditorUtility.SetDirty(target);
                AssetDatabase.SaveAssetIfDirty(target);
                m_LastWritten = compiled;
                m_LastTargetGuid = guid;
                return new ClipWriteResult { Success = true, WasDiff = diff, Applied = applied };
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                // 途中まで書いた可能性があるので、次は全体を同期する
                Reset();
                return ClipWriteResult.Fail(FailedKey, e.Message);
            }
        }

        /// <summary>
        /// クリップに書き込めるか（P1-BAK-12、P1-BAK-13）。アセットでない、.anim でない（FBX のサブアセットなど）、
        /// 変更できないパッケージ内にある、読み取り専用のファイル、バージョン管理で編集できない、のいずれかなら false。
        /// </summary>
        public static bool IsWritable(AnimationClip clip, out string reasonKey)
        {
            reasonKey = null;
            if (clip == null) { reasonKey = NotWritableKey; return false; }
            var path = AssetDatabase.GetAssetPath(clip);
            if (string.IsNullOrEmpty(path)) { reasonKey = "save.notAnAsset"; return false; }
            if (!path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase) || !AssetDatabase.IsMainAsset(clip))
            {
                reasonKey = "save.readOnlySubAsset";
                return false;
            }
            if (path.StartsWith("Packages/", StringComparison.Ordinal))
            {
                var info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(path);
                if (info == null || (info.source != UnityEditor.PackageManager.PackageSource.Embedded && info.source != UnityEditor.PackageManager.PackageSource.Local))
                {
                    reasonKey = "save.immutablePackage";
                    return false;
                }
            }
            try
            {
                var full = Path.GetFullPath(path);
                if (File.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReadOnly) != 0)
                {
                    reasonKey = "save.readOnlyFile";
                    return false;
                }
            }
            catch (Exception)
            {
                // パスの解決に失敗しても書き込みの段階で検出する
            }
            if (!AssetDatabase.IsOpenForEdit(path))
            {
                reasonKey = "save.notOpenForEdit";
                return false;
            }
            return true;
        }
    }
}
