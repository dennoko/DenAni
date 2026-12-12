using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Humanoid
{
    /// <summary>PoseMath（マネージドの姿勢計算）のテスト。Unity のネイティブ実装との一致は PoseMathUnityParityTests で見る。</summary>
    public class PoseMathTests
    {
        private static void AssertVector(Vector3 expected, Vector3 actual, float tolerance = 1e-5f, string message = null) =>
            Assert.Less(PoseMath.Length(expected - actual), tolerance, $"{message} expected {expected}, actual {actual}");

        private static void AssertRotation(Quaternion expected, Quaternion actual, float toleranceDegrees = 1e-3f, string message = null) =>
            Assert.Less(PoseMath.Angle(expected, actual) * PoseMath.Rad2Deg, toleranceDegrees, $"{message} expected {expected}, actual {actual}");

        [Test]
        public void Euler_FollowsUnityConvention()
        {
            // Quaternion.Euler(0, 90, 0) * forward = right
            AssertVector(new Vector3(1f, 0f, 0f), PoseMath.Rotate(PoseMath.EulerToQuaternion(new Vector3(0f, 90f, 0f)), new Vector3(0f, 0f, 1f)));
            // Z → X → Y の順: (1,0,0) を Z で 90° → (0,1,0)、X で 90° → (0,0,1)
            AssertVector(new Vector3(0f, 0f, 1f), PoseMath.Rotate(PoseMath.EulerToQuaternion(new Vector3(90f, 0f, 90f)), new Vector3(1f, 0f, 0f)));
            // X の正の回転は +Y を +Z へ
            AssertVector(new Vector3(0f, 0f, 1f), PoseMath.Rotate(PoseMath.EulerToQuaternion(new Vector3(90f, 0f, 0f)), new Vector3(0f, 1f, 0f)));
        }

        [Test]
        public void Euler_RoundTrip()
        {
            var rng = new TestRandom(42);
            for (int i = 0; i < 500; i++)
            {
                Quaternion q = rng.Rotation();
                Vector3 e = PoseMath.QuaternionToEuler(q);
                AssertRotation(q, PoseMath.EulerToQuaternion(e), 0.05f, $"#{i} euler {e}");
                Assert.LessOrEqual(Mathf.Abs(e.x), 90.0001f);
            }
        }

        [Test]
        public void Euler_WithReference_StaysNearReference()
        {
            var e = new Vector3(30f, 350f, 10f);
            Quaternion q = PoseMath.EulerToQuaternion(e);
            AssertVector(e, PoseMath.QuaternionToEuler(q, e), 1e-2f);
            // 別解（180 − x, y + 180, z + 180）に近い参照なら、そちらを選ぶ
            var alt = new Vector3(150f, 530f, 190f);
            AssertVector(alt, PoseMath.QuaternionToEuler(q, alt + new Vector3(2f, -2f, 1f)), 1e-2f);
            Assert.AreEqual(725f, PoseMath.WrapNear(5f, 720f), 1e-4f);
        }

        [Test]
        public void FromTo_MapsDirections_IncludingOpposite()
        {
            var rng = new TestRandom(5);
            for (int i = 0; i < 200; i++)
            {
                Vector3 a = rng.OnUnitSphere(), b = rng.OnUnitSphere();
                AssertVector(b, PoseMath.Rotate(PoseMath.FromTo(a, b), a), 1e-5f);
                AssertVector(-a, PoseMath.Rotate(PoseMath.FromTo(a, -a), a), 1e-5f);
            }
            AssertRotation(PoseMath.Identity, PoseMath.FromTo(Vector3.zero, new Vector3(1f, 0f, 0f)));
        }

        [Test]
        public void SwingTwist_Recomposes_AndTwistIsAboutAxis()
        {
            var rng = new TestRandom(8);
            for (int i = 0; i < 200; i++)
            {
                Quaternion q = rng.Rotation(170f);
                Vector3 axis = rng.OnUnitSphere();
                PoseMath.SwingTwist(q, axis, out var swing, out var twist);
                AssertRotation(q, PoseMath.Mul(swing, twist));
                // ツイストは軸を動かさない。スウィングの回転軸は axis に垂直
                AssertVector(axis, PoseMath.Rotate(twist, axis), 1e-4f);
                PoseMath.ToAngleAxis(swing, out float angle, out Vector3 swingAxis);
                if (angle > 1e-3f) Assert.Less(Mathf.Abs(PoseMath.Dot(swingAxis, axis)), 1e-3f);
            }
        }

        [Test]
        public void FrameRotation_AlignsPrimaryExactly_AndSecondaryInPlane()
        {
            var rng = new TestRandom(11);
            for (int i = 0; i < 200; i++)
            {
                Vector3 p0 = rng.OnUnitSphere(), s0 = rng.OnUnitSphere(), p1 = rng.OnUnitSphere(), s1 = rng.OnUnitSphere();
                Quaternion q = PoseMath.FrameRotation(p0, s0, p1, s1);
                AssertVector(p1, PoseMath.Rotate(q, p0), 1e-4f);
                Vector3 s0r = PoseMath.Normalize(PoseMath.RejectFrom(PoseMath.Rotate(q, s0), p1));
                Vector3 s1r = PoseMath.Normalize(PoseMath.RejectFrom(s1, p1));
                AssertVector(s1r, s0r, 1e-3f);
            }
        }

        [Test]
        public void LookRotation_MatchesBasis()
        {
            Quaternion q = PoseMath.LookRotation(new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f));
            AssertVector(new Vector3(1f, 0f, 0f), PoseMath.Rotate(q, new Vector3(0f, 0f, 1f)));
            AssertVector(new Vector3(0f, 1f, 0f), PoseMath.Rotate(q, new Vector3(0f, 1f, 0f)));
        }

        [Test]
        public void Slerp_Endpoints_AndHalfAngle()
        {
            Quaternion a = PoseMath.AngleAxis(0.2f, new Vector3(0f, 1f, 0f));
            Quaternion b = PoseMath.AngleAxis(1.4f, new Vector3(0f, 1f, 0f));
            AssertRotation(a, PoseMath.Slerp(a, b, 0f));
            AssertRotation(b, PoseMath.Slerp(a, b, 1f));
            AssertRotation(PoseMath.AngleAxis(0.8f, new Vector3(0f, 1f, 0f)), PoseMath.Slerp(a, b, 0.5f));
            // 符号が逆でも最短経路
            AssertRotation(PoseMath.AngleAxis(0.8f, new Vector3(0f, 1f, 0f)), PoseMath.Slerp(a, PoseMath.Negate(b), 0.5f));
        }

        [Test]
        public void ClampAngle_AndFraction()
        {
            Quaternion q = PoseMath.AngleAxis(1.5f, new Vector3(1f, 0f, 0f));
            Assert.AreEqual(0.5f, PoseMath.Angle(PoseMath.ClampAngle(q, 0.5f)), 1e-5f);
            Assert.AreEqual(1.5f, PoseMath.Angle(PoseMath.ClampAngle(q, 2f)), 1e-5f);
            Assert.AreEqual(0.75f, PoseMath.Angle(PoseMath.Fraction(q, 0.5f)), 1e-5f);
        }

        [Test]
        public void Normalize_HandlesDegenerateInput()
        {
            AssertRotation(PoseMath.Identity, PoseMath.Normalize(new Quaternion(0f, 0f, 0f, 0f)));
            AssertRotation(PoseMath.Identity, PoseMath.Normalize(new Quaternion(float.NaN, 0f, 0f, 1f)));
            Assert.AreEqual(Vector3.zero, PoseMath.Normalize(Vector3.zero));
            Assert.IsTrue(PoseMath.IsFinite(PoseMath.Inverse(new Quaternion(0f, 0f, 0f, 0f))));
        }
    }
}
