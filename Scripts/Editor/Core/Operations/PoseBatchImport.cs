using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>一括取り込みの結果。</summary>
    public sealed class PoseBatchImportResult
    {
        /// <summary>保存した .denpose のパス。</summary>
        public List<string> Saved { get; } = new List<string>();
        /// <summary>選んだ部位の値が無くて飛ばしたクリップの名前。</summary>
        public List<string> Empty { get; } = new List<string>();
        /// <summary>読み込みか保存に失敗したクリップの名前。</summary>
        public List<string> Failed { get; } = new List<string>();
        /// <summary>途中で取り消されたか（それまでに保存した分は残る）。</summary>
        public bool Canceled { get; internal set; }
    }

    /// <summary>
    /// 複数の .anim を、それぞれ 1 つのポーズとしてポーズ集に登録する。名前はクリップ名（同じ名前があれば番号が付く）。
    /// サムネイルは付かない。
    /// </summary>
    public static class PoseBatchImport
    {
        /// <param name="clips">取り込むクリップ（null と重複は飛ばす）。</param>
        /// <param name="time">各クリップのポーズを取り出す時刻（秒）。</param>
        /// <param name="parts">取り込む部位。</param>
        /// <param name="tags">すべてのポーズに付けるタグ（null でよい）。</param>
        /// <param name="avatarRoot">検査に使うアバターのルート（null でよい）。</param>
        /// <param name="progress">（処理中の番号、総数、クリップ名）を受け取り、続けるなら true を返す（null でよい）。</param>
        public static PoseBatchImportResult Run(IReadOnlyList<AnimationClip> clips, float time, PoseParts parts, IReadOnlyList<string> tags = null,
            GameObject avatarRoot = null, Func<int, int, string, bool> progress = null)
        {
            var result = new PoseBatchImportResult();
            if (clips == null) return result;
            var targets = new List<AnimationClip>();
            var seen = new HashSet<AnimationClip>();
            foreach (var c in clips)
                if (c != null && seen.Add(c)) targets.Add(c);
            targets.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));

            for (int i = 0; i < targets.Count; i++)
            {
                var clip = targets[i];
                if (progress != null && !progress(i, targets.Count, clip.name))
                {
                    result.Canceled = true;
                    break;
                }
                try
                {
                    var file = PoseLibraryOperations.FromClip(clip, time, parts, clip.name, avatarRoot);
                    if (file == null)
                    {
                        result.Empty.Add(clip.name);
                        continue;
                    }
                    if (tags != null)
                        foreach (var t in tags) PoseLibraryOperations.AddTag(file, t);
                    if (PoseFileIO.SaveNew(file, out string path).Success) result.Saved.Add(path);
                    else result.Failed.Add(clip.name);
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    result.Failed.Add(clip.name);
                }
            }
            return result;
        }

        /// <summary>Project ウィンドウで選んでいるもの（フォルダの中を含む）にある AnimationClip。</summary>
        public static AnimationClip[] SelectedClips() => Selection.GetFiltered<AnimationClip>(SelectionMode.DeepAssets);
    }
}
