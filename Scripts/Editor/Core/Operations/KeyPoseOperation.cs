using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>キー登録（K）の範囲（UI_UX_PLAN.md §4.4、§4.5）。</summary>
    public enum KeyScope
    {
        /// <summary>
        /// K: 作業モードで決める。
        /// <list type="bullet">
        /// <item>ブロッキング（Humanoid）: 全身（<see cref="FullBody"/>）</item>
        /// <item>仕上げ、または Humanoid でないアバター: 未登録の変更があればそれだけ（<see cref="Changed"/>）、
        ///   無ければ選んだボーンとトラック（<see cref="Selection"/>）、何も選んでいなければ全身</item>
        /// </list>
        /// </summary>
        Default = 0,

        /// <summary>
        /// Shift+K: モードに関係なく全身。Humanoid は全 Muscle と RootT / RootQ（値は仮ポーズを含む今の値）に、
        /// 未登録の変更（Generic、BlendShape など）を加えたもの。Humanoid でないアバターは、キーのある Transform のトラックすべてに
        /// 未登録の変更を加えたもの。
        /// </summary>
        FullBody = 1,

        /// <summary>未登録の変更（Pending と Interaction）だけ。</summary>
        Changed = 2,

        /// <summary>選んだボーン（Humanoid はそのボーンの Muscle、Hips は Root。Generic はそのパスの Transform のトラック）と選んだトラック。</summary>
        Selection = 3,
    }

    /// <summary><see cref="KeyPoseOperation.Build"/> の入力（セッションに依存しない形）。</summary>
    public sealed class KeyPoseRequest
    {
        /// <summary>範囲。</summary>
        public KeyScope Scope = KeyScope.Default;
        /// <summary>作業モード（<see cref="KeyScope.Default"/> の解決に使う）。</summary>
        public WorkMode Mode = WorkMode.Refine;
        /// <summary>アバターが Humanoid か。</summary>
        public bool IsHumanoid = true;
        /// <summary>カーブの無い Muscle と RootT / RootQ の既定値（null なら Muscle は 0、カーブの無い Root はキーにしない）。</summary>
        public HumanPoseData? RestPose;
        /// <summary>選択のチャンネル（<see cref="PoseChannelSets.CollectSelectionChannels"/>）。null か空なら選択なし。</summary>
        public ICollection<ChannelId> SelectionChannels;
    }

    /// <summary>
    /// キー登録の一本化（UI_UX_PLAN.md §4.4。K / Shift+K / HUD の「キー登録」の共通の入口）。
    /// 値は「仮ポーズを含む今の値」で、評価は作業モードの評価器（ブロッキングならステップ。<see cref="EditSession.CreateSampler()"/>）を使う。
    /// 確定は <see cref="CommitOverridesOperation.Build"/> の規則（既存キーの接線モードを保つ、トラックが無ければ追加、
    /// ロック中のトラックは新しい時刻にキーを作らずに警告、Passthrough は飛ばす）で、1 つのコマンド（Undo 1 回）にまとめる。
    /// キーにしたチャンネルは仮ポーズから外す（キーにできなかったチャンネルは仮ポーズに残る）。
    /// </summary>
    public static class KeyPoseOperation
    {
        public const string LabelKey = CommitOverridesOperation.LabelKey;
        /// <summary>キーにするものが無いときのエラー。</summary>
        public const string NothingToKeyKey = "op.nothingToKey";

        /// <summary><see cref="KeyScope.Default"/> などを実際の範囲（FullBody / Changed / Selection）に解決する。</summary>
        public static KeyScope ResolveScope(KeyScope scope, WorkMode mode, bool isHumanoid, bool hasChanges, bool hasSelection)
        {
            if (scope != KeyScope.Default) return scope;
            if (mode == WorkMode.Blocking && isHumanoid) return KeyScope.FullBody;
            if (hasChanges) return KeyScope.Changed;
            if (hasSelection) return KeyScope.Selection;
            return KeyScope.FullBody;
        }

        /// <summary>
        /// キーにする値を計算する。sampler はドキュメントの評価器（作業モードに従ったもの）、overrides は仮ポーズ（null 可）。
        /// resolved に実際の範囲を返す。
        /// </summary>
        public static ChannelValues ComputeValues(IReadOnlyClipDocument document, IChannelSampler sampler, ChannelOverrideBuffer overrides, int frame,
            KeyPoseRequest request, out KeyScope resolved)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (sampler == null) throw new ArgumentNullException(nameof(sampler));
            request = request ?? new KeyPoseRequest();
            var effective = overrides != null ? overrides.GetEffectiveOverrides() : new ChannelValues();
            bool hasSelection = request.SelectionChannels != null && request.SelectionChannels.Count > 0;
            resolved = ResolveScope(request.Scope, request.Mode, request.IsHumanoid, effective.Count > 0, hasSelection);
            float time = FrameMath.FrameToTime(Math.Max(0, frame), document.FrameRate);
            var values = new ChannelValues();

            switch (resolved)
            {
                case KeyScope.Changed:
                    values.SetAll(effective);
                    break;

                case KeyScope.Selection:
                    if (hasSelection)
                    {
                        foreach (var ch in request.SelectionChannels)
                            if (TryResolve(ch, document, sampler, effective, time, request.RestPose, out float v)) values.Set(ch, v);
                    }
                    break;

                default: // FullBody
                    if (request.IsHumanoid)
                    {
                        var channels = new List<ChannelId>();
                        PoseChannelSets.AddFullBodyChannels(channels);
                        foreach (var ch in channels)
                            if (TryResolve(ch, document, sampler, effective, time, request.RestPose, out float v)) values.Set(ch, v);
                    }
                    else
                    {
                        foreach (var t in document.Tracks)
                        {
                            if (t.Passthrough || t.Curve.Count == 0) continue;
                            if (t.Channel.Kind != ChannelKind.Binding || !t.Channel.Binding.IsTransform) continue;
                            if (TryResolve(t.Channel, document, sampler, effective, time, null, out float v)) values.Set(t.Channel, v);
                        }
                    }
                    // 未登録の変更（Generic、BlendShape、IK ゴールなど）も確定する
                    values.SetAll(effective);
                    break;
            }
            return values;
        }

        /// <summary>
        /// frame にキーを登録するコマンドを作る。キーにするものが無ければ ErrorKey = <see cref="NothingToKeyKey"/>。
        /// </summary>
        public static OperationResult Build(IReadOnlyClipDocument document, IChannelSampler sampler, ChannelOverrideBuffer overrides, int frame,
            KeyPoseRequest request)
        {
            var values = ComputeValues(document, sampler, overrides, frame, request, out _);
            if (values.Count == 0) return OperationResult.Fail(NothingToKeyKey);
            return CommitOverridesOperation.Build(document, values, frame);
        }

        /// <summary>
        /// セッションで K を実行する（frame を省略すると今のフレーム）。作業モード、選択、Humanoid の休止姿勢はセッションから取る。
        /// 実行したら（または同じ値のキーが既にあれば）、キーにしたチャンネルを仮ポーズから外す。
        /// </summary>
        public static OperationResult Run(EditSession session, KeyScope scope = KeyScope.Default, int? frame = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var request = CreateRequest(session, scope);
            int f = frame ?? session.Viewport.Time.CurrentFrame;
            using var record = session.Overrides.Record(null, f);
            var result = Build(session.Document, session.CreateSampler(), session.Overrides, f, request);
            if (!result.Success || result.Command == null) return result;
            OperationRunner.Run(session, result);
            // Execute が false になるのは同じ値のキーが既にあるときなので、その場合もキーになっているとみなす
            session.Overrides.RemovePending(result.CommittedChannels);
            return result;
        }

        /// <summary>セッションから <see cref="KeyPoseRequest"/> を作る。</summary>
        public static KeyPoseRequest CreateRequest(EditSession session, KeyScope scope)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var service = HumanoidPoseService.Get(session);
            return new KeyPoseRequest
            {
                Scope = scope,
                Mode = session.Viewport.WorkMode,
                IsHumanoid = PoseChannelSets.IsHumanoid(session),
                RestPose = service != null ? service.Context.RestPose : (HumanPoseData?)null,
                SelectionChannels = PoseChannelSets.CollectSelectionChannels(session),
            };
        }

        /// <summary>
        /// チャンネルの今の値: 仮ポーズ → ドキュメントの評価 → 既定値（Muscle は休止姿勢か 0、Root は休止姿勢）。
        /// 値が決まらなければ false（カーブも休止姿勢も無い Root、トラックの無い Generic のチャンネル）。
        /// </summary>
        public static bool TryResolve(ChannelId channel, IReadOnlyClipDocument document, IChannelSampler sampler, IReadOnlyChannelValues overrides,
            float time, HumanPoseData? restPose, out float value)
        {
            if (overrides != null && overrides.TryGetValue(channel, out value)) return true;
            if (sampler != null && sampler.TryEvaluate(channel, time, out value)) return true;
            switch (channel.Kind)
            {
                case ChannelKind.Muscle:
                    value = restPose.HasValue && restPose.Value.IsValid && channel.Index >= 0 && channel.Index < restPose.Value.Muscles.Length
                        ? restPose.Value.Muscles[channel.Index] : 0f;
                    return true;
                case ChannelKind.Root:
                    if (restPose.HasValue && restPose.Value.IsValid)
                    {
                        var rest = restPose.Value;
                        int c = channel.Index;
                        if (c >= 0 && c < 3) { value = rest.BodyPosition[c]; return true; }
                        if (c >= 3 && c < 7) { value = rest.BodyRotation[c - 3]; return true; }
                    }
                    break;
            }
            value = 0f;
            return false;
        }
    }
}
