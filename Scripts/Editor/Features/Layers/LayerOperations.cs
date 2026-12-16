using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Layers
{
    /// <summary>
    /// レイヤーの操作（P2-LAY-01、02、06）。すべて「コマンドを作るだけ」で、実行は <see cref="FeatureOperations.Run"/>。
    /// UI（WP5b のレイヤーパネル）はこれを呼ぶ。
    /// </summary>
    public static class LayerOperations
    {
        public const string NoLayerKey = "layers.notFound";
        public const string SessionOnlyNoticeKey = "layers.sessionOnlyNotice";
        public const string NoLayersKey = "layers.none";
        public const string LockedTrackKey = "features.lockedTrackSkipped";

        /// <summary>ドキュメントにレイヤーがあるか（セッション終了の確認でレイヤーが失われる旨を出すかの判定。P2-LAY-05）。</summary>
        public static bool HasLayers(IReadOnlyClipDocument document) => (document?.GetExtension<LayerSetExtension>()?.Count ?? 0) > 0;

        /// <summary>レイヤーの一覧（無ければ空）。</summary>
        public static IReadOnlyList<AnimationLayer> GetLayers(IReadOnlyClipDocument document) =>
            document?.GetExtension<LayerSetExtension>()?.Layers ?? (IReadOnlyList<AnimationLayer>)Array.Empty<AnimationLayer>();

        /// <summary>空のレイヤーを追加する（index -1 は最上段）。最初のレイヤーなら Notices に <see cref="SessionOnlyNoticeKey"/> を入れる。</summary>
        public static FeatureOperationResult AddLayer(IReadOnlyClipDocument document, string name, LayerBlendMode mode = LayerBlendMode.Override, int index = -1)
        {
            return AddLayer(document, new LayerProperties(name, mode), null, index);
        }

        /// <summary>トラック付きのレイヤーを追加する。</summary>
        public static FeatureOperationResult AddLayer(IReadOnlyClipDocument document, LayerProperties properties, IEnumerable<LayerTrack> tracks, int index = -1)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var ext = document.GetExtension<LayerSetExtension>();
            int id = ext?.NextLayerId ?? 1;
            var layer = new AnimationLayer(id, properties ?? new LayerProperties(), tracks);
            var result = FeatureOperationResult.Ok(LayerStructureCommand.Add(document, layer, index));
            if (ext == null || ext.Count == 0) result.Notices.Add(SessionOnlyNoticeKey);
            result.AffectedChannels.AddRange(layer.Channels);
            return result;
        }

        /// <summary>
        /// 別のクリップのドキュメントの内容からレイヤーを作って追加する（P2-LAY-02）。Passthrough のトラックは取り込まない。
        /// フレームレートが違えば時刻はそのまま（秒）で取り込む。
        /// </summary>
        public static FeatureOperationResult AddLayerFromDocument(IReadOnlyClipDocument document, IReadOnlyClipDocument source, string name,
            LayerBlendMode mode = LayerBlendMode.Override, int index = -1)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var tracks = new List<LayerTrack>();
            foreach (var t in source.Tracks)
            {
                if (t.Passthrough || t.Curve.Count == 0) continue;
                tracks.Add(new LayerTrack(t.Channel, t.Curve.Clone()));
            }
            return AddLayer(document, new LayerProperties(string.IsNullOrEmpty(name) ? source.Name : name, mode), tracks, index);
        }

        /// <summary>.anim を読み込んでレイヤーとして追加する（P2-LAY-02）。読み込みの警告は Warnings に入る。</summary>
        public static FeatureOperationResult AddLayerFromClip(IReadOnlyClipDocument document, AnimationClip clip, GameObject avatarRoot = null,
            LayerBlendMode mode = LayerBlendMode.Override, int index = -1)
        {
            if (clip == null) return FeatureOperationResult.Error("layers.noClip");
            var read = ClipReader.Read(clip, avatarRoot);
            var result = AddLayerFromDocument(document, read.Document, clip.name, mode, index);
            foreach (var issue in read.Issues) result.Warnings.Add(issue.Code);
            return result;
        }

        public static FeatureOperationResult RemoveLayer(IReadOnlyClipDocument document, int layerId)
        {
            var cmd = LayerStructureCommand.Remove(document, layerId);
            return cmd != null ? FeatureOperationResult.Ok(cmd) : FeatureOperationResult.Error(NoLayerKey, layerId);
        }

        public static FeatureOperationResult MoveLayer(IReadOnlyClipDocument document, int layerId, int newIndex)
        {
            if (document?.GetExtension<LayerSetExtension>()?.Find(layerId) == null) return FeatureOperationResult.Error(NoLayerKey, layerId);
            var cmd = LayerStructureCommand.Move(document, layerId, newIndex);
            return cmd != null ? FeatureOperationResult.Ok(cmd) : FeatureOperationResult.NoChange();
        }

        /// <summary>設定を変える（change は今の設定から新しい設定を作る）。interactionId が同じ連続操作は 1 件にまとまる。</summary>
        public static FeatureOperationResult SetProperties(IReadOnlyClipDocument document, int layerId, Func<LayerProperties, LayerProperties> change, string interactionId = null)
        {
            if (change == null) throw new ArgumentNullException(nameof(change));
            var layer = document?.GetExtension<LayerSetExtension>()?.Find(layerId);
            if (layer == null) return FeatureOperationResult.Error(NoLayerKey, layerId);
            var cmd = LayerPropertiesCommand.Create(document, layerId, change(layer.Properties), interactionId);
            return cmd != null ? FeatureOperationResult.Ok(cmd) : FeatureOperationResult.NoChange();
        }

        public static FeatureOperationResult SetWeight(IReadOnlyClipDocument document, int layerId, float weight, string interactionId = null) =>
            SetProperties(document, layerId, p => p.WithWeight(weight), interactionId);

        public static FeatureOperationResult SetMuted(IReadOnlyClipDocument document, int layerId, bool muted) =>
            SetProperties(document, layerId, p => p.WithMuted(muted));

        public static FeatureOperationResult SetSolo(IReadOnlyClipDocument document, int layerId, bool solo) =>
            SetProperties(document, layerId, p => p.WithSolo(solo));

        public static FeatureOperationResult SetMode(IReadOnlyClipDocument document, int layerId, LayerBlendMode mode) =>
            SetProperties(document, layerId, p => p.WithMode(mode));

        public static FeatureOperationResult Rename(IReadOnlyClipDocument document, int layerId, string name) =>
            SetProperties(document, layerId, p => p.WithName(name));

        public static FeatureOperationResult SetMask(IReadOnlyClipDocument document, int layerId, LayerMaskData mask) =>
            SetProperties(document, layerId, p => p.WithMask(mask));

        public static FeatureOperationResult SetAdditiveReferenceTime(IReadOnlyClipDocument document, int layerId, float time) =>
            SetProperties(document, layerId, p => p.WithAdditiveReferenceTime(time));

        /// <summary>レイヤーの 1 チャンネルのカーブを置き換える（curve が null なら削除）。</summary>
        public static FeatureOperationResult SetLayerCurve(IReadOnlyClipDocument document, int layerId, ChannelId channel, IReadOnlyCurve curve, string interactionId = null)
        {
            if (document?.GetExtension<LayerSetExtension>()?.Find(layerId) == null) return FeatureOperationResult.Error(NoLayerKey, layerId);
            var cmd = LayerTrackKeysCommand.Create(document, layerId, channel, curve, interactionId);
            var r = cmd != null ? FeatureOperationResult.Ok(cmd) : FeatureOperationResult.NoChange();
            r.AffectedChannels.Add(channel);
            return r;
        }

        /// <summary>
        /// レイヤーのチャンネルにキーを打つ（同じ時刻のキーは値を置き換え、接線モードは保つ。新しいキーは ClampedAuto）。
        /// 周囲の自動接線は計算し直す。
        /// </summary>
        public static FeatureOperationResult SetLayerKeys(IReadOnlyClipDocument document, int layerId, IReadOnlyChannelValues values, float time, string interactionId = null)
        {
            var layer = document?.GetExtension<LayerSetExtension>()?.Find(layerId);
            if (layer == null) return FeatureOperationResult.Error(NoLayerKey, layerId);
            if (values == null || values.Count == 0) return FeatureOperationResult.NoChange();
            var composite = new CompositeCommand("cmd.layer.setKeys", interactionId);
            var affected = new List<ChannelId>();
            foreach (var kv in values)
            {
                var curve = layer.TryGetCurve(kv.Key, out var existing) ? existing.Clone() : new Curve();
                int i = curve.FindKeyIndex(time);
                if (i >= 0) curve.SetKey(curve[i].WithValue(kv.Value));
                else i = curve.AddKey(new Key(time, kv.Value));
                i = curve.FindKeyIndex(time);
                if (i >= 0) curve.UpdateTangentsAround(i, includeFree: false);
                var cmd = LayerTrackKeysCommand.Create(document, layerId, kv.Key, curve);
                if (cmd == null) continue;
                composite.Add(cmd);
                affected.Add(kv.Key);
            }
            if (composite.IsEmpty) return FeatureOperationResult.NoChange();
            var r = FeatureOperationResult.Ok(composite);
            r.AffectedChannels.AddRange(affected);
            return r;
        }

        /// <summary>
        /// 上書きバッファ（Interaction &gt; Pending）の値を、レイヤーの現在フレームのキーにする。値はレイヤー自身の値としてそのまま書く
        /// （Additive やウェイト 1 未満のレイヤーでは、合成後の見た目とは一致しない。UI で注意を出すこと）。
        /// 実行して成功したら、登録したチャンネルを Pending から外す。
        /// </summary>
        public static FeatureOperationResult CommitOverridesToLayer(EditSession session, int layerId, IEnumerable<ChannelId> channels = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var values = session.Overrides.GetEffectiveOverrides();
            if (channels != null)
            {
                var filter = new HashSet<ChannelId>(channels);
                var filtered = new ChannelValues();
                foreach (var kv in values) if (filter.Contains(kv.Key)) filtered.Set(kv.Key, kv.Value);
                values = filtered;
            }
            float time = session.Viewport.Time.GetCurrentTime(session.Document.FrameRate);
            var result = SetLayerKeys(session.Document, layerId, values, time);
            using var record = session.Overrides.Record();
            if (result.Success && result.HasCommand && FeatureOperations.Run(session, result))
                session.Overrides.RemovePending(result.AffectedChannels);
            return result;
        }
    }

    /// <summary>
    /// レイヤーの統合（P2-LAY-06）。下から upToLayerId（省略時は全部）までのレイヤーを、今の合成結果のとおりにベースの
    /// トラックへ焼き込み、それらのレイヤーを削除する。1 つの Undo 単位。
    /// 統合するレイヤーの寄与はコンパイルと同じ規則（ミュート、ソロ、ウェイト、マスク）で計算するので、見た目は変わらない
    /// （ソロ中に統合すると、寄与していないレイヤーは失われる）。ロック中のトラックは書き換えず、Warnings に入れる。
    /// </summary>
    public static class MergeLayersOperation
    {
        public const string LabelKey = "cmd.layer.merge";

        public static FeatureOperationResult Build(IReadOnlyClipDocument document, int? upToLayerId = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var ext = document.GetExtension<LayerSetExtension>();
            if (ext == null || ext.Count == 0) return FeatureOperationResult.Error(LayerOperations.NoLayersKey);
            int upTo = ext.Count - 1;
            if (upToLayerId.HasValue)
            {
                upTo = ext.IndexOf(upToLayerId.Value);
                if (upTo < 0) return FeatureOperationResult.Error(LayerOperations.NoLayerKey, upToLayerId.Value);
            }
            var merged = new HashSet<int>();
            for (int i = 0; i <= upTo; i++) merged.Add(ext.Layers[i].Id);
            bool Include(AnimationLayer l) => merged.Contains(l.Id) && ext.IsEffective(l);

            var channels = new HashSet<ChannelId>();
            for (int i = 0; i <= upTo; i++) foreach (var ch in ext.Layers[i].Channels) channels.Add(ch);

            var composite = new CompositeCommand(LabelKey);
            var result = FeatureOperationResult.Ok(composite);
            var contributors = new List<LayerContribution>();
            var processedGroups = new HashSet<TrackGroupId>();
            var members = new List<ChannelId>(4);
            var setKeys = new SetKeysCommand(LabelKey);
            var sorted = new List<ChannelId>(channels);
            sorted.Sort();

            foreach (var ch in sorted)
            {
                bool grouped = TrackGroupRules.TryClassify(ch, out var groupId, out var kind, out _);
                if (grouped && TrackGroupRules.IsQuaternionKind(kind))
                {
                    if (!processedGroups.Add(groupId)) continue;
                    members.Clear();
                    TrackGroupRules.TryGetSiblings(ch, members);
                    var bases = new CompiledCurve[4];
                    bool skip = false;
                    for (int i = 0; i < 4; i++)
                    {
                        if (document.TryGetTrackByChannel(members[i], out var t))
                        {
                            if (t.Passthrough) skip = true;
                            bases[i] = CompiledCurve.FromTrack(t);
                        }
                    }
                    if (skip) continue;
                    contributors.Clear();
                    if (LayerBlender.GetGroupContributors(ext, members, contributors, Include) == 0) continue;
                    var blended = LayerBlender.BlendQuaternionGroup(members, bases, contributors, document.FrameRate, document.LengthFrames);
                    if (blended == null) continue;
                    foreach (var c in blended) WriteBase(document, c, composite, setKeys, result);
                    continue;
                }

                CompiledCurve baseCurve = null;
                if (document.TryGetTrackByChannel(ch, out var track))
                {
                    if (track.Passthrough) continue;
                    baseCurve = CompiledCurve.FromTrack(track);
                }
                contributors.Clear();
                if (LayerBlender.GetContributors(ext, ch, contributors, Include) == 0) continue;
                var curve = LayerBlender.BlendScalar(ch, baseCurve, contributors, document.FrameRate, document.LengthFrames);
                if (curve != null) WriteBase(document, curve, composite, setKeys, result);
            }
            if (!setKeys.IsEmpty) composite.Add(setKeys);

            // 上の段から削除する（下の段の位置はずれないので、統合前のドキュメントの位置で作ったコマンドがそのまま使える）
            for (int i = upTo; i >= 0; i--)
            {
                var remove = LayerStructureCommand.Remove(document, ext.Layers[i].Id);
                if (remove != null) composite.Add(remove);
            }
            return result;
        }

        /// <summary>セッションで統合を実行する。</summary>
        public static FeatureOperationResult Run(EditSession session, int? upToLayerId = null)
        {
            var r = Build(session.Document, upToLayerId);
            FeatureOperations.Run(session, r);
            return r;
        }

        private static void WriteBase(IReadOnlyClipDocument document, CompiledCurve curve, CompositeCommand composite, SetKeysCommand setKeys, FeatureOperationResult result)
        {
            result.AffectedChannels.Add(curve.Channel);
            if (document.TryGetTrackByChannel(curve.Channel, out var track))
            {
                if (track.Locked)
                {
                    if (!result.Warnings.Contains(LayerOperations.LockedTrackKey)) result.Warnings.Add(LayerOperations.LockedTrackKey);
                    return;
                }
                setKeys.Add(document, track.Id, curve.Keys);
                return;
            }
            var c = new Curve(curve.Keys) { PreWrapMode = curve.PreWrapMode, PostWrapMode = curve.PostWrapMode };
            composite.Add(new AddTrackCommand(curve.Channel, c));
        }
    }
}
