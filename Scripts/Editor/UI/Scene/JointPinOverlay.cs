using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// ピン止めした関節の目印。目標の位置に水色の枠を描き、関節がそこから離れていれば（届かない、別のフレームを表示している）
    /// 赤にして点線で結ぶ。
    /// </summary>
    [DenAniExtension(OverlayId, Order = 70)]
    public sealed class JointPinOverlay : ISceneOverlay
    {
        public const string OverlayId = "denani.scene.jointPins";
        /// <summary>離れているとみなす距離（ワールド）。</summary>
        public const float WarnDistance = 0.005f;

        private static readonly Color s_Held = new Color(0.2f, 0.9f, 1f, 1f);
        private static readonly Color s_Missed = new Color(1f, 0.25f, 0.2f, 1f);

        public string Id => OverlayId;
        public int Order => 70;
        public bool Enabled => true;

        public void Draw(SceneOverlayContext context)
        {
            var pins = context.Session.Viewport.Pins;
            var animator = context.Session.Avatar?.Animator;
            if (pins.Count == 0 || animator == null || !animator.isHuman) return;
            var previous = Handles.color;
            foreach (var pin in pins.All)
            {
                var bone = animator.GetBoneTransform(JointPinOperation.BoneOf(pin.Joint));
                if (bone == null) continue;
                var target = context.Tool.WorkspaceToWorld(pin.Position);
                bool missed = Vector3.Distance(target, bone.position) > WarnDistance;
                float size = HandleUtility.GetHandleSize(target) * 0.12f;
                Handles.color = missed ? s_Missed : s_Held;
                Handles.DrawWireCube(target, Vector3.one * size);
                Handles.DrawWireDisc(target, context.SceneView.camera.transform.forward, size);
                if (missed) Handles.DrawDottedLine(target, bone.position, 3f);
            }
            Handles.color = previous;
        }
    }
}
