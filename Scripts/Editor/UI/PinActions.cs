using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;

namespace Dennokoworks.DenAni.Editor.UI
{
    /// <summary>関節のピン止めの UI からの操作（Scene の右クリック、全身図の右クリック、スライダー）。</summary>
    public static class PinActions
    {
        /// <summary>ピン止めを使えるか（Humanoid で IK が使える）。</summary>
        public static bool IsAvailable(EditSession session) => TryGetContext(session, out _);

        public static bool IsPinned(EditSession session, PinJoint joint) => session != null && session.Viewport.Pins.IsPinned(joint);

        /// <summary>メニューの項目の名前（肘・膝は位置だけなので説明を変える）。</summary>
        public static string MenuLabel(PinJoint joint) =>
            UiText.Get(JointPinOperation.PinsRotation(joint) ? "ui.pin.pin" : "ui.pin.pinPosition");

        /// <summary>今の位置と回転でピン止めする。ピン止め済みなら解除する。</summary>
        public static void Toggle(EditSession session, PinJoint joint)
        {
            if (session == null) return;
            var pins = session.Viewport.Pins;
            if (!pins.Remove(joint))
            {
                if (!TryGetContext(session, out var context)) return;
                var pose = JointPinOperation.SampleBase(session, context);
                if (JointPinOperation.TryCapture(context.Converter, context.Rig, pose, joint, out var pin)) pins.Set(pin);
            }
            SceneView.RepaintAll();
        }

        public static void ClearAll(EditSession session)
        {
            session?.Viewport.Pins.Clear();
            SceneView.RepaintAll();
        }

        /// <summary>
        /// スライダーの値を、ピンを守る値を足して Interaction に置く。proposed はスライダーの値（確定のときに <see cref="Follow"/> へ渡す）。
        /// </summary>
        public static void SetInteraction(EditSession session, ChannelValues proposed)
        {
            if (session.Viewport.Pins.Count == 0 || !TryGetContext(session, out var context))
            {
                session.Overrides.SetInteraction(proposed);
                return;
            }
            var values = JointPinOperation.Apply(context.Converter, context.Rig, JointPinOperation.SampleBase(session, context),
                proposed, session.Viewport.Pins, JointPinOperation.ManipulatedBy(proposed.Channels));
            using (session.Overrides.BeginBatch())
            {
                session.Overrides.ClearInteraction();
                session.Overrides.SetInteraction(values);
            }
        }

        /// <summary>動かした関節のピンを新しい位置へ移す（確定の直前に、同じ Undo の記録の中で呼ぶ）。</summary>
        public static void Follow(EditSession session, ChannelValues proposed)
        {
            if (session == null || proposed == null || session.Viewport.Pins.Count == 0 || !TryGetContext(session, out var context)) return;
            JointPinOperation.Follow(context.Converter, context.Rig, JointPinOperation.SampleBase(session, context), proposed,
                session.Viewport.Pins, JointPinOperation.ManipulatedBy(proposed.Channels));
        }

        private static bool TryGetContext(EditSession session, out HumanoidPoseContext context)
        {
            var service = session != null ? HumanoidPoseService.Get(session) : null;
            context = service != null && service.Rig != null ? service.Context : null;
            return context != null;
        }
    }
}
