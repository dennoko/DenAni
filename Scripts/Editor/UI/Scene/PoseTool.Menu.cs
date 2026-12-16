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
        // ---------------- Ctrl+C / Ctrl+V ----------------

        /// <summary>
        /// Scene ビューの Copy / Paste のコマンドを、ボーンを選んでいるときだけ横取りする（ポーズのコピーと貼り付け）。
        /// ボーンを選んでいなければ何もしない（Event を Use しないので、Unity の複製などに渡る）。横取りしたら true。
        /// </summary>
        private static bool HandleCommand(ToolContext context, Event e)
        {
            if (e.type != EventType.ValidateCommand && e.type != EventType.ExecuteCommand) return false;
            string name = e.commandName;
            if (name != "Copy" && name != "Paste") return false;
            var session = context.Session;
            if (!PoseToolActions.HasBoneSelection(session)) return false;
            if (e.type == EventType.ExecuteCommand)
            {
                if (name == "Copy") CopyPose(context);
                else PastePose(context);
            }
            e.Use();
            return true;
        }

        private static void CopyPose(ToolContext context)
        {
            int n = PoseToolActions.CopyPose(context.Session);
            Notify(context, n > 0 ? "ui.scene.notice.poseCopied" : "ui.scene.notice.nothingToCopy", n);
        }

        private static void PastePose(ToolContext context)
        {
            var result = PoseToolActions.PastePose(context.Session, context.AutoKey);
            EditActions.Report(context.Runtime, result);
            context.RequestSample();
            SceneView.RepaintAll();
        }

        private static void Notify(ToolContext context, string key, params object[] args)
        {
            var issue = new ValidationIssue(ValidationSeverity.Info, key, key, args);
            if (context.Runtime != null) context.Runtime.Notify(issue);
            else Debug.Log("[DenAni] " + issue.Message);
        }

        // ---------------- 右クリックのメニュー ----------------

        private void ShowContextMenu(ToolContext context, IReadOnlyList<SceneBone> bones, SceneBone bone, IkHandle? effector = null)
        {
            var session = context.Session;
            var menu = new GenericMenu();
            string name = BoneDisplayName(bone);

            // IK エフェクタ（手首・足首の立方体）の右クリック: ハンドルの空間とねじれの分配（IM7、P1-IK-07）
            if (effector.HasValue)
            {
                AddIkSpaceItems(menu, context, effector.Value);
                menu.AddSeparator(string.Empty);
            }

            menu.AddItem(new GUIContent(SceneUiText.Get("ui.scene.menu.reset")), false, () =>
            {
                if (PoseToolActions.ResetBone(session, bone.HumanBone, bone.Path) > 0)
                    Notify(context, "ui.scene.notice.boneReset", name);
                AfterMenu(context);
            });

            if (PoseToolActions.TryGetMirrorParts(bone.HumanBone, out var source, out var target))
            {
                menu.AddItem(new GUIContent(SceneUiText.Format("ui.scene.menu.mirror", PartName(source), PartName(target))), false, () =>
                {
                    EditActions.Report(context.Runtime, PoseToolActions.MirrorToOtherSide(session, source, context.AutoKey));
                    AfterMenu(context);
                });
            }
            else menu.AddDisabledItem(new GUIContent(SceneUiText.Get("ui.scene.menu.mirrorUnavailable")));

            if (PoseToolActions.TryGetPart(bone.HumanBone, out var part))
            {
                menu.AddItem(new GUIContent(SceneUiText.Format("ui.scene.menu.selectPart", PartName(part))), false, () =>
                {
                    PoseToolActions.SelectPart(session, SceneBones.Get(session.Avatar), part, bone.HumanBone);
                    IkToolState.Selected = null;
                    AfterMenu(context);
                });
            }
            else menu.AddDisabledItem(new GUIContent(SceneUiText.Get("ui.scene.menu.selectPartUnavailable")));

            var channels = PoseToolActions.ChannelsOfBone(session.Document, bone.HumanBone, bone.Path);
            int frame = session.Viewport.Time.CurrentFrame;
            var deleteContent = new GUIContent(SceneUiText.Get("ui.scene.menu.deleteKey"));
            if (PoseToolActions.CollectKeysAtFrame(session.Document, channels, frame).Count > 0)
            {
                menu.AddItem(deleteContent, false, () =>
                {
                    var result = PoseToolActions.BuildDeleteKeysAtFrame(session.Document, channels, frame);
                    context.Run(result);
                    EditActions.Report(context.Runtime, result);
                    AfterMenu(context);
                });
            }
            else menu.AddDisabledItem(deleteContent);

            // 接地（Humanoid だけ）
            if (PoseChannelSets.IsHumanoid(session))
            {
                menu.AddSeparator(string.Empty);
                if (GroundingOperation.TryGetFootOfBone(bone.HumanBone, out var foot))
                {
                    menu.AddItem(new GUIContent(SceneUiText.Get(foot == GroundFoot.Left ? "ui.scene.menu.plantLeft" : "ui.scene.menu.plantRight")), false, () =>
                    {
                        EditActions.PlantFoot(session, context.Runtime, foot);
                        AfterMenu(context);
                    });
                }
                menu.AddItem(new GUIContent(SceneUiText.Get("ui.scene.menu.groundBody")), false, () =>
                {
                    EditActions.GroundBody(session, context.Runtime);
                    AfterMenu(context);
                });
            }

            AddPinItems(menu, context, bone);

            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent(SceneUiText.Get("ui.scene.menu.copyPose")), false, () => CopyPose(context));
            var pasteContent = new GUIContent(SceneUiText.Get("ui.scene.menu.pastePose"));
            if (PoseClipboard.HasPose) menu.AddItem(pasteContent, false, () => PastePose(context));
            else menu.AddDisabledItem(pasteContent);
            menu.ShowAsContext();
        }

        private static void AddPinItems(GenericMenu menu, ToolContext context, SceneBone bone)
        {
            var session = context.Session;
            if (!PinActions.IsAvailable(session)) return;
            menu.AddSeparator(string.Empty);
            if (bone.HumanBone >= 0 && JointPinOperation.TryGetJoint((HumanBodyBones)bone.HumanBone, out var joint))
            {
                menu.AddItem(new GUIContent(PinActions.MenuLabel(joint)), PinActions.IsPinned(session, joint), () =>
                {
                    PinActions.Toggle(session, joint);
                    AfterMenu(context);
                });
            }
            else menu.AddDisabledItem(new GUIContent(SceneUiText.Get("ui.pin.unsupported")));
            if (session.Viewport.Pins.Count > 0)
            {
                menu.AddItem(new GUIContent(SceneUiText.Get("ui.pin.clearAll")), false, () =>
                {
                    PinActions.ClearAll(session);
                    AfterMenu(context);
                });
            }
        }

        private static void AddIkSpaceItems(GenericMenu menu, ToolContext context, IkHandle handle)
        {
            string root = SceneUiText.Get("ui.scene.menu.ikSpace") + "/";
            var current = IkToolState.GetSpace(handle);
            var reference = IkToolState.GetReferenceObject(handle);
            void Set(IkHandleSpace? space, Transform obj)
            {
                IkToolState.SetSpace(handle, space, obj);
                AfterMenu(context);
            }

            menu.AddItem(new GUIContent(root + SceneUiText.Get("ui.scene.menu.ikSpace.follow")), !current.HasValue, () => Set(null, null));
            menu.AddItem(new GUIContent(root + SceneUiText.Get("ui.scene.menu.ikSpace.local")), current == IkHandleSpace.Local, () => Set(IkHandleSpace.Local, null));
            menu.AddItem(new GUIContent(root + SceneUiText.Get("ui.scene.menu.ikSpace.world")), current == IkHandleSpace.World, () => Set(IkHandleSpace.World, null));
            var selected = Selection.activeTransform;
            if (selected != null)
            {
                string objName = SceneUiText.Format("ui.scene.menu.ikSpace.object", selected.name);
                menu.AddItem(new GUIContent(root + objName), current == IkHandleSpace.Object && reference == selected, () => Set(IkHandleSpace.Object, selected));
            }
            else
            {
                string objName = reference != null
                    ? SceneUiText.Format("ui.scene.menu.ikSpace.object", reference.name)
                    : SceneUiText.Get("ui.scene.menu.ikSpace.objectNone");
                menu.AddDisabledItem(new GUIContent(root + objName), current == IkHandleSpace.Object);
            }
            menu.AddItem(new GUIContent(SceneUiText.Get("ui.scene.menu.distributeTwist")), IkToolState.Settings.DistributeTwist, () =>
            {
                IkToolState.Settings.DistributeTwist = !IkToolState.Settings.DistributeTwist;
                AfterMenu(context);
            });
        }

        private static void AfterMenu(ToolContext context)
        {
            context.RequestSample();
            SceneView.RepaintAll();
        }
    }
}
