using Dennokoworks.DenAni.Humanoid.Workspace;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Xpbd
{
    /// <summary>
    /// 粒子の位置からボーンの回転を再構成する（ARCHITECTURE.md §10.6）。
    /// 1 方向のボーンは、親の回転の変化で運んだ回転に、子の方向を合わせるスウィングを掛ける（元のツイストを保つ）。
    /// Hips と胸（体幹の最上位）は、上方向と左右方向の 2 方向から座標系を作る。
    /// </summary>
    public static class RotationReconstructor
    {
        /// <summary>
        /// 親の回転の変化で運んだ回転（ローカル回転を保ったときのワールド回転）。
        /// </summary>
        public static Quaternion Carry(Quaternion parentNew, Quaternion parentOld, Quaternion boneOld) =>
            PoseMath.Normalize(PoseMath.Mul(PoseMath.Mul(parentNew, PoseMath.Inverse(parentOld)), boneOld));

        /// <summary>
        /// スウィング: 親の変化で運んだ後、子への方向 dirOld（運ぶ前）が dirNew に一致するように最小の回転を掛ける。
        /// </summary>
        public static Quaternion Swing(Quaternion parentNew, Quaternion parentOld, Quaternion boneOld, Vector3 dirOld, Vector3 dirNew)
        {
            Quaternion delta = PoseMath.Mul(parentNew, PoseMath.Inverse(parentOld));
            Quaternion carried = PoseMath.Normalize(PoseMath.Mul(delta, boneOld));
            Vector3 carriedDir = PoseMath.Rotate(delta, dirOld);
            return PoseMath.Normalize(PoseMath.Mul(PoseMath.FromTo(carriedDir, dirNew), carried));
        }

        /// <summary>
        /// 2 方向: (primaryOld, secondaryOld) を (primaryNew, secondaryNew) に移す回転を boneOld に掛ける。主方向は正確に一致する。
        /// </summary>
        public static Quaternion TwoAxis(Quaternion boneOld, Vector3 primaryOld, Vector3 secondaryOld, Vector3 primaryNew, Vector3 secondaryNew) =>
            PoseMath.Normalize(PoseMath.Mul(PoseMath.FrameRotation(primaryOld, secondaryOld, primaryNew, secondaryNew), boneOld));
    }
}
