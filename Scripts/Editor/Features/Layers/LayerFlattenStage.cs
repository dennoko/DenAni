using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;

namespace Dennokoworks.DenAni.Editor.Features.Layers
{
    /// <summary>
    /// レイヤーを 1 本にするステージ（BakePhase.LayerFlatten / 0、全モード）。ベース（前の段の出力）に、ドキュメントの
    /// <see cref="LayerSetExtension"/> の有効なレイヤーを下から順に重ねる（計算は <see cref="LayerBlender"/>）。
    /// 全モードで同じ結果を出すので、プレビューと保存・書き出しは一致する（P2-LAY-03）。
    /// <para>
    /// 差分コンパイル: レイヤーのコマンドは影響するチャンネルを ChangeSet.Channels に記録する（<see cref="LayerCommandUtil"/>）。
    /// このステージはそれに加えて、クォータニオンのグループの兄弟、全コンパイル・拡張の変更・長さの変更のときは現在のレイヤーの
    /// 全チャンネルを作り直す。状態は持たない（ExtensionRegistry の単一のインスタンスを全セッションで共有する）。
    /// </para>
    /// Passthrough のベースのカーブには触れない。
    /// </summary>
    [DenAniExtension("features.layerFlatten", Order = 0)]
    public sealed class LayerFlattenStage : IBakeStage
    {
        public BakePhase Phase => BakePhase.LayerFlatten;
        public int OrderInPhase => 0;
        public bool RunsIn(CompileMode mode) => true;

        public void MapDirty(CompileState state, ISet<ChannelId> dirtyIn, ISet<ChannelId> dirtyOut)
        {
            var ext = state.Document.GetExtension<LayerSetExtension>();
            var changes = state.Changes;
            bool broad = state.IsFullCompile || changes.IsFullReset || changes.LengthChanged ||
                         Contains(changes.Extensions, LayerSetExtension.TypeIdValue);
            if (ext != null && broad) ext.CollectChannels(dirtyOut);

            // クォータニオンのグループはまとめて合成するので、兄弟も作り直す
            var siblings = new List<ChannelId>(4);
            var snapshot = new List<ChannelId>(dirtyOut);
            foreach (var ch in snapshot)
            {
                if (!TrackGroupRules.TryClassify(ch, out _, out var kind, out _) || !TrackGroupRules.IsQuaternionKind(kind)) continue;
                siblings.Clear();
                if (TrackGroupRules.TryGetSiblings(ch, siblings)) dirtyOut.UnionWith(siblings);
            }
        }

        public void Execute(CompileState state, IReadOnlyCollection<ChannelId> dirty)
        {
            var ext = state.Document.GetExtension<LayerSetExtension>();
            if (ext == null || ext.Count == 0) return;
            float fps = state.Document.FrameRate;
            int length = state.Document.LengthFrames;
            var contributors = new List<LayerContribution>();
            var processedGroups = new HashSet<TrackGroupId>();
            var members = new List<ChannelId>(4);

            foreach (var ch in dirty)
            {
                bool grouped = TrackGroupRules.TryClassify(ch, out var groupId, out var kind, out _);
                if (grouped && TrackGroupRules.IsQuaternionKind(kind))
                {
                    if (!processedGroups.Add(groupId)) continue;
                    members.Clear();
                    TrackGroupRules.TryGetSiblings(ch, members);
                    var bases = new CompiledCurve[4];
                    bool passthrough = false;
                    for (int i = 0; i < 4; i++)
                    {
                        bases[i] = state.Get(members[i]);
                        if (bases[i] != null && bases[i].IsPassthrough) passthrough = true;
                    }
                    if (passthrough) continue;
                    contributors.Clear();
                    if (LayerBlender.GetGroupContributors(ext, members, contributors) == 0) continue;
                    var blended = LayerBlender.BlendQuaternionGroup(members, bases, contributors, fps, length);
                    if (blended == null) continue;
                    foreach (var c in blended) state.Set(c);
                    continue;
                }

                var baseCurve = state.Get(ch);
                if (baseCurve != null && baseCurve.IsPassthrough) continue;
                contributors.Clear();
                if (LayerBlender.GetContributors(ext, ch, contributors) == 0) continue;
                var result = LayerBlender.BlendScalar(ch, baseCurve, contributors, fps, length);
                if (result != null && !ReferenceEquals(result, baseCurve)) state.Set(result);
            }
        }

        private static bool Contains(IReadOnlyCollection<string> set, string value)
        {
            if (set == null) return false;
            foreach (var s in set) if (s == value) return true;
            return false;
        }
    }
}
