using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Viewport
{
    /// <summary>ピン止めできる関節。値は IK のエフェクタ（IkEffector）と同じ。</summary>
    public enum PinJoint
    {
        LeftHand = 0,
        RightHand = 1,
        LeftFoot = 2,
        RightFoot = 3,
        Hips = 4,
        LeftElbow = 7,
        RightElbow = 8,
        LeftKnee = 9,
        RightKnee = 10,
    }

    /// <summary>1 つのピン。位置と回転は姿勢の作業領域（アバター基準）の値で、ピン止めした瞬間のもの。</summary>
    [Serializable]
    public struct JointPin
    {
        public PinJoint Joint;
        public Vector3 Position;
        public Quaternion Rotation;

        public bool SameTarget(in JointPin other) => Position.Equals(other.Position) && Rotation.Equals(other.Rotation);
    }

    /// <summary>
    /// ピン止めした関節（Docs/Impl/PIN_DESIGN.md）。編集中だけの状態で、クリップには保存しない。
    /// </summary>
    [Serializable]
    public sealed class PinState
    {
        [SerializeField] private List<JointPin> m_Pins = new List<JointPin>();

        /// <summary>ピンが増減、移動したとき。</summary>
        public event Action Changed;

        private List<JointPin> Pins => m_Pins ?? (m_Pins = new List<JointPin>());
        public IReadOnlyList<JointPin> All => Pins;
        public int Count => Pins.Count;

        public bool IsPinned(PinJoint joint) => IndexOf(joint) >= 0;

        public bool TryGet(PinJoint joint, out JointPin pin)
        {
            int i = IndexOf(joint);
            pin = i >= 0 ? Pins[i] : default;
            return i >= 0;
        }

        /// <summary>ピンを足すか、同じ関節のピンを置き換える。</summary>
        public void Set(in JointPin pin)
        {
            int i = IndexOf(pin.Joint);
            if (i < 0) Pins.Add(pin);
            else if (Pins[i].SameTarget(pin)) return;
            else Pins[i] = pin;
            Changed?.Invoke();
        }

        public bool Remove(PinJoint joint)
        {
            int i = IndexOf(joint);
            if (i < 0) return false;
            Pins.RemoveAt(i);
            Changed?.Invoke();
            return true;
        }

        public void Clear()
        {
            if (Pins.Count == 0) return;
            Pins.Clear();
            Changed?.Invoke();
        }

        private int IndexOf(PinJoint joint)
        {
            for (int i = 0; i < Pins.Count; i++)
                if (Pins[i].Joint == joint) return i;
            return -1;
        }
    }
}
