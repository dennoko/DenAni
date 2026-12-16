using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.Layers
{
    /// <summary>ポーズブレンドの入力元の 1 つの入力欄（パネルごとに作る。値は欄が持つ）。</summary>
    public interface IPoseBlendInput
    {
        /// <summary>入力欄（無ければ null）。</summary>
        VisualElement Root { get; }
        /// <summary>入力元のポーズを読む。読めなければ false と、エラーのローカライズキー。</summary>
        bool TrySample(out ChannelValues pose, out string errorKey);
    }

    /// <summary>
    /// ポーズブレンドの入力元（拡張ポイント）。標準は「別のフレーム」「別のクリップのフレーム」「コピーしたポーズ」。
    /// IM5 のポーズライブラリなどは、実装に [DenAniExtension] を付ければ、ポーズブレンドの入力元の選択肢に出る。
    /// 実装のインスタンスは全セッションで共有する（状態は <see cref="IPoseBlendInput"/> に持つ）。
    /// </summary>
    public interface IPoseBlendSource
    {
        string Id { get; }
        /// <summary>表示名のローカライズキー（"&lt;key&gt;.tooltip" も登録する）。</summary>
        string LabelKey { get; }
        int Order { get; }
        bool IsAvailable(EditSession session);
        IPoseBlendInput CreateInput(PanelContext context);
    }

    /// <summary>入力元の取得（Order の順）。</summary>
    public static class PoseBlendSources
    {
        public static List<IPoseBlendSource> GetAvailable(EditSession session)
        {
            var list = new List<IPoseBlendSource>();
            foreach (var s in ExtensionRegistry.GetAll<IPoseBlendSource>())
                if (s != null && s.IsAvailable(session)) list.Add(s);
            list.Sort((a, b) => a.Order.CompareTo(b.Order));
            return list;
        }
    }

    /// <summary>別のフレーム（同じクリップ）のポーズ。</summary>
    [DenAniExtension("features.poseBlend.frame", Order = 0)]
    public sealed class FramePoseBlendSource : IPoseBlendSource
    {
        public string Id => "frame";
        public string LabelKey => "features.poseBlend.source.frame";
        public int Order => 0;
        public bool IsAvailable(EditSession session) => session != null;

        public IPoseBlendInput CreateInput(PanelContext context) => new Input(context);

        private sealed class Input : IPoseBlendInput
        {
            private readonly PanelContext m_Context;
            private readonly IntegerField m_Frame;

            public Input(PanelContext context)
            {
                m_Context = context;
                m_Frame = new IntegerField(L10n.Get("features.poseBlend.frame")) { value = 0, tooltip = FeatureUi.TooltipOf("features.poseBlend.frame") };
                Root = m_Frame;
            }

            public VisualElement Root { get; }

            public bool TrySample(out ChannelValues pose, out string errorKey)
            {
                pose = null;
                errorKey = null;
                var session = m_Context.Session;
                if (session == null) { errorKey = "layers.poseBlend.noSession"; return false; }
                int frame = Mathf.Clamp(m_Frame.value, 0, session.Document.LengthFrames);
                pose = PoseBlend.SampleFrame(session, frame);
                return true;
            }
        }
    }

    /// <summary>別のクリップ（アセット）の、指定したフレームのポーズ。</summary>
    [DenAniExtension("features.poseBlend.clip", Order = 0)]
    public sealed class ClipPoseBlendSource : IPoseBlendSource
    {
        public string Id => "clip";
        public string LabelKey => "features.poseBlend.source.clip";
        public int Order => 10;
        public bool IsAvailable(EditSession session) => session != null;

        public IPoseBlendInput CreateInput(PanelContext context) => new Input(context);

        private sealed class Input : IPoseBlendInput
        {
            private readonly PanelContext m_Context;
            private readonly ObjectField m_Clip;
            private readonly IntegerField m_Frame;

            public Input(PanelContext context)
            {
                m_Context = context;
                m_Clip = new ObjectField(L10n.Get("features.poseBlend.clip")) { objectType = typeof(AnimationClip), allowSceneObjects = false, tooltip = FeatureUi.TooltipOf("features.poseBlend.clip") };
                m_Frame = new IntegerField(L10n.Get("features.poseBlend.clipFrame")) { value = 0, tooltip = FeatureUi.TooltipOf("features.poseBlend.clipFrame") };
                var root = new VisualElement();
                root.Add(m_Clip);
                root.Add(m_Frame);
                Root = root;
            }

            public VisualElement Root { get; }

            public bool TrySample(out ChannelValues pose, out string errorKey)
            {
                pose = null;
                errorKey = null;
                var clip = m_Clip.value as AnimationClip;
                if (clip == null) { errorKey = "layers.noClip"; return false; }
                float fps = clip.frameRate > 0f ? clip.frameRate : 60f;
                float time = Mathf.Clamp(m_Frame.value / fps, 0f, clip.length);
                pose = PoseBlend.SampleClip(clip, time, m_Context.Session?.Avatar?.Root);
                return true;
            }
        }
    }

    /// <summary>コピーしたポーズ（ポーズのパネルの「コピー」で作ったもの）。</summary>
    [DenAniExtension("features.poseBlend.clipboard", Order = 0)]
    public sealed class ClipboardPoseBlendSource : IPoseBlendSource
    {
        public string Id => "clipboard";
        public string LabelKey => "features.poseBlend.source.clipboard";
        public int Order => 20;
        public bool IsAvailable(EditSession session) => session != null;

        public IPoseBlendInput CreateInput(PanelContext context) => new Input();

        private sealed class Input : IPoseBlendInput
        {
            public VisualElement Root => null;

            public bool TrySample(out ChannelValues pose, out string errorKey)
            {
                pose = null;
                errorKey = null;
                if (!PoseClipboard.HasPose) { errorKey = "op.clipboardEmpty"; return false; }
                pose = new ChannelValues(PoseClipboard.Current);
                return true;
            }
        }
    }
}
