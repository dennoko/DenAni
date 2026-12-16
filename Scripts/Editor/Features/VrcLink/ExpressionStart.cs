using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Panels;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.VrcLink
{
    /// <summary>SkinnedMeshRenderer 1 つの BlendShape の一覧。</summary>
    public sealed class BlendShapeSource
    {
        public BlendShapeSource(string path, string rendererName, IReadOnlyList<string> names)
        {
            Path = path ?? string.Empty;
            RendererName = rendererName ?? string.Empty;
            Names = names;
        }

        /// <summary>アバターのルートからのパス。</summary>
        public string Path { get; }
        public string RendererName { get; }
        public IReadOnlyList<string> Names { get; }
        public string DisplayName => string.IsNullOrEmpty(Path) ? RendererName : Path;
        public ChannelId Channel(string blendShapeName) => BlendShapePanel.Channel(Path, blendShapeName);
    }

    /// <summary>
    /// 表情のアニメーションの開始（P2-VRC-06）。アバターの BlendShape の一覧から選んだものを、現在のフレームのキーとして
    /// 追加する（FX 用の表情クリップの最初のキー）。値は今の見た目（仮ポーズ、トラックの評価、アバターの初期値の順）。
    /// </summary>
    public static class ExpressionStart
    {
        public const string NothingSelectedKey = "vrcLink.expression.nothing";

        /// <summary>アバターの BlendShape のある SkinnedMeshRenderer（階層の順）。</summary>
        public static List<BlendShapeSource> ListSources(GameObject avatarRoot)
        {
            var result = new List<BlendShapeSource>();
            if (avatarRoot == null) return result;
            foreach (var r in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = r.sharedMesh;
                if (mesh == null || mesh.blendShapeCount == 0) continue;
                var names = new List<string>(mesh.blendShapeCount);
                for (int i = 0; i < mesh.blendShapeCount; i++) names.Add(mesh.GetBlendShapeName(i));
                result.Add(new BlendShapeSource(AnimationUtility.CalculateTransformPath(r.transform, avatarRoot.transform), r.name, names));
            }
            return result;
        }

        /// <summary>名前に text を含む BlendShape（大文字小文字を区別しない。空なら全部）。</summary>
        public static List<string> Filter(IReadOnlyList<string> names, string text)
        {
            var result = new List<string>();
            if (names == null) return result;
            foreach (var n in names)
                if (string.IsNullOrEmpty(text) || n.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0) result.Add(n);
            return result;
        }

        /// <summary>選んだ BlendShape を現在のフレームのキーにするコマンドを作る（実行は呼び出し側）。</summary>
        public static OperationResult Build(EditSession session, BlendShapeSource source, IEnumerable<string> selected)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            if (source == null || selected == null) return OperationResult.Error(NothingSelectedKey);
            var sampler = session.CreateSampler();
            float time = session.Viewport.Time.GetCurrentTime(session.Document.FrameRate);
            var values = new ChannelValues();
            foreach (var name in selected)
            {
                var ch = source.Channel(name);
                float v;
                if (session.Overrides.TryGetOverride(ch, out float ov)) v = ov;
                else if (sampler != null && sampler.TryEvaluate(ch, time, out float ev)) v = ev;
                else if (session.Avatar != null && session.Avatar.InitialValues.TryGetValue(ch.Binding, out float iv)) v = iv;
                else v = 0f;
                values.Set(ch, v);
            }
            if (values.Count == 0) return OperationResult.Error(NothingSelectedKey);
            return CommitOverridesOperation.Build(session.Document, values, session.Viewport.Time.CurrentFrame);
        }
    }
}
