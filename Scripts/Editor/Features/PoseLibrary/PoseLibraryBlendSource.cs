using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.Features.Layers;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.PoseLibrary
{
    /// <summary>
    /// ポーズ集（IM5）のポーズを、ポーズブレンド（IM11。<see cref="IPoseBlendSource"/>）の入力元にする。
    /// 一覧は <see cref="PoseLibraryOperations.Scan"/>、値はアバターに合わせた <see cref="PoseLibraryApply.Prepare(EditSession, DenPoseFile, PoseApplyOptions)"/> の
    /// <see cref="PoseApplyPlan.Values"/>。実装のインスタンスは共有で、状態（選んだポーズ、反転）は入力欄が持つ。
    /// </summary>
    [DenAniExtension("features.poseBlend.poseLibrary", Order = 0)]
    public sealed class PoseLibraryBlendSource : IPoseBlendSource
    {
        public string Id => "poseLibrary";
        public string LabelKey => "features.poseBlend.source.poseLibrary";
        public int Order => 30;
        public bool IsAvailable(EditSession session) => session != null;

        public IPoseBlendInput CreateInput(PanelContext context) => new Input(context);

        private sealed class Input : IPoseBlendInput
        {
            private readonly PanelContext m_Context;
            private readonly DropdownField m_Pose;
            private readonly Toggle m_Mirror;
            private List<PoseLibraryEntry> m_Entries = new List<PoseLibraryEntry>();

            public Input(PanelContext context)
            {
                m_Context = context;
                var root = new VisualElement();
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                m_Pose = new DropdownField(L10n.Get("features.poseBlend.poseLibrary.pose")) { tooltip = FeatureUi.TooltipOf("features.poseBlend.poseLibrary.pose") };
                m_Pose.style.flexGrow = 1;
                row.Add(m_Pose);
                var refresh = new Button(Reload)
                {
                    text = L10n.Get("features.poseBlend.poseLibrary.refresh"),
                    tooltip = FeatureUi.TooltipOf("features.poseBlend.poseLibrary.refresh"),
                };
                row.Add(refresh);
                root.Add(row);
                m_Mirror = FeatureUi.Toggle("features.poseBlend.poseLibrary.mirror", false, _ => { });
                root.Add(m_Mirror);
                Root = root;
                Reload();
            }

            public VisualElement Root { get; }

            private void Reload()
            {
                string folder = DenAniProjectSettings.NormalizePoseFolder(DenAniProjectSettings.instance.PoseLibraryFolder);
                m_Entries = PoseLibraryOperations.Scan(folder);
                var names = new List<string>();
                foreach (var e in m_Entries) names.Add(e.DisplayName);
                m_Pose.choices = names;
                if (names.Count > 0) m_Pose.SetValueWithoutNotify(names[0]);
                else m_Pose.SetValueWithoutNotify(string.Empty);
            }

            public bool TrySample(out ChannelValues pose, out string errorKey)
            {
                pose = null;
                errorKey = null;
                var session = m_Context.Session;
                if (session == null) { errorKey = "layers.poseBlend.noSession"; return false; }
                int index = m_Pose.index;
                if (index < 0 || index >= m_Entries.Count) { errorKey = "features.poseBlend.poseLibrary.none"; return false; }
                var load = PoseLibraryOperations.Load(m_Entries[index].AssetPath, out var file);
                if (!load.Success) { errorKey = load.ErrorKey; return false; }
                var plan = PoseLibraryApply.Prepare(session, file, new PoseApplyOptions { Parts = PoseParts.All, Mirror = m_Mirror.value });
                if (plan == null || plan.Values.Count == 0) { errorKey = PoseLibraryApply.NothingToApplyKey; return false; }
                pose = plan.Values;
                return true;
            }
        }
    }
}
