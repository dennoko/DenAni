using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Humanoid
{
    /// <summary>PoseMath（マネージド）と Unity のネイティブ実装（Quaternion.Euler など）の一致。Unity 上でだけ意味がある。</summary>
    public class PoseMathUnityParityTests
    {
        [Test]
        public void EulerToQuaternion_MatchesQuaternionEuler()
        {
            var rng = new TestRandom(100);
            for (int i = 0; i < 200; i++)
            {
                var e = new Vector3(rng.Range(-180f, 180f), rng.Range(-180f, 180f), rng.Range(-180f, 180f));
                float angle = Quaternion.Angle(Quaternion.Euler(e), PoseMath.EulerToQuaternion(e));
                Assert.Less(angle, 0.01f, e.ToString());
            }
        }

        [Test]
        public void QuaternionToEuler_RepresentsSameRotationAsEulerAngles()
        {
            var rng = new TestRandom(101);
            for (int i = 0; i < 200; i++)
            {
                Quaternion q = rng.Rotation();
                Vector3 mine = PoseMath.QuaternionToEuler(q);
                Assert.Less(Quaternion.Angle(Quaternion.Euler(mine), Quaternion.Euler(q.eulerAngles)), 0.05f);
            }
        }

        [Test]
        public void RotateAndMul_MatchUnity()
        {
            var rng = new TestRandom(102);
            for (int i = 0; i < 100; i++)
            {
                Quaternion a = rng.Rotation(), b = rng.Rotation();
                Vector3 v = rng.InsideUnitSphere();
                Assert.Less(PoseMath.Length(a * v - PoseMath.Rotate(a, v)), 1e-5f);
                Assert.Less(Quaternion.Angle(a * b, PoseMath.Mul(a, b)), 0.01f);
                Assert.Less(Quaternion.Angle(Quaternion.Inverse(a), PoseMath.Inverse(a)), 0.01f);
            }
        }

        [Test]
        public void LookRotationAndAngleAxis_MatchUnity()
        {
            var rng = new TestRandom(103);
            for (int i = 0; i < 100; i++)
            {
                Vector3 f = rng.OnUnitSphere(), up = rng.OnUnitSphere();
                if (Mathf.Abs(Vector3.Dot(f, up)) > 0.99f) continue;
                Assert.Less(Quaternion.Angle(Quaternion.LookRotation(f, up), PoseMath.LookRotation(f, up)), 0.01f);
                float deg = rng.Range(-170f, 170f);
                Assert.Less(Quaternion.Angle(Quaternion.AngleAxis(deg, up), PoseMath.AngleAxis(deg * PoseMath.Deg2Rad, up)), 0.01f);
            }
        }
    }
}
