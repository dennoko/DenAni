using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    public sealed partial class PoseTool
    {
        // ---------------- 表示名とホバー ----------------

        /// <summary>部位の表示名。</summary>
        public static string PartName(HumanPart part) => SceneUiText.Get("ui.scene.part." + part);

        /// <summary>ボーンの表示名（Humanoid は HumanBodyBones の名前、Generic は Transform の名前）。</summary>
        public static string BoneDisplayName(SceneBone bone)
        {
            if (bone == null) return string.Empty;
            if (bone.HumanBone >= 0 && bone.HumanBone < (int)HumanBodyBones.LastBone)
            {
                var hb = (HumanBodyBones)bone.HumanBone;
                // ローカライズしたボーン名（R2b の UiText）。無ければ英語の名前
                string localized = UiText.GetBoneName(hb);
                return string.IsNullOrEmpty(localized) || localized.StartsWith("ui.bone.", System.StringComparison.Ordinal)
                    ? ObjectNames.NicifyVariableName(hb.ToString())
                    : localized;
            }
            return bone.Transform != null ? bone.Transform.name : bone.Path;
        }

        /// <summary>ボーンの状態の文字（未登録の変更 / キーあり / キーなし、ロック中）。</summary>
        public static string StateText(BoneStatus state)
        {
            string s;
            if ((state & BoneStatus.Pending) != 0) s = SceneUiText.Get("ui.scene.state.pending");
            else if ((state & BoneStatus.KeyedAtCurrentFrame) != 0) s = SceneUiText.Get("ui.scene.state.keyed");
            else s = SceneUiText.Get("ui.scene.state.none");
            if ((state & BoneStatus.Locked) != 0) s += " · " + SceneUiText.Get("ui.scene.state.locked");
            return s;
        }

        private void DrawHoverLabel(ToolContext context, IReadOnlyList<SceneBone> bones, PickCandidate hover)
        {
            string text;
            var query = BoneStateQuery.For(context.Session);
            if (hover.Kind == PickKind.Bone)
            {
                var bone = BoneAt(bones, hover.Id);
                if (bone == null) return;
                text = BoneDisplayName(bone) + "  " + StateText(SceneBones.GetState(query, bone));
            }
            else
            {
                var handle = (IkHandle)hover.Id;
                text = SceneUiText.Format("ui.scene.hover.ik", SceneUiText.Get("ui.scene.ik." + handle));
                var bone = BoneOfCandidate(bones, hover);
                if (bone != null) text += "  " + StateText(SceneBones.GetState(query, bone));
            }
            if (m_LabelStyle == null)
            {
                m_LabelStyle = new GUIStyle(EditorStyles.miniLabel)
                {
                    normal = { textColor = Color.white },
                    padding = new RectOffset(4, 4, 1, 1),
                };
            }
            var content = new GUIContent(text);
            var size = m_LabelStyle.CalcSize(content);
            var rect = new Rect(hover.Screen.x + 12f, hover.Screen.y - size.y - 6f, size.x, size.y);
            Handles.BeginGUI();
            EditorGUI.DrawRect(rect, UiColors.SceneLabelBackground);
            GUI.Label(rect, content, m_LabelStyle);
            Handles.EndGUI();
        }
    }
}
