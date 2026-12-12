using System;
using UnityEngine;

namespace Dennokoworks.DenAni.Humanoid.Workspace
{
    /// <summary>
    /// 姿勢計算用の数学関数。すべてマネージドコードで書いてあり、ネイティブ呼び出し
    /// （Quaternion.Euler、AngleAxis、FromToRotation、Slerp、LookRotation、Inverse など）を使わない。
    /// そのため結果が決定的で、Unity の外（純 C# の単体テスト）でも動く。
    /// クォータニオンの規約は Unity と同じ（Hamilton 積、q * v で回転、Euler は Z → X → Y の順）。
    /// </summary>
    public static class PoseMath
    {
        /// <summary>ラジアン → 度。</summary>
        public const float Rad2Deg = (float)(180.0 / Math.PI);
        /// <summary>度 → ラジアン。</summary>
        public const float Deg2Rad = (float)(Math.PI / 180.0);

        /// <summary>単位クォータニオン。</summary>
        public static Quaternion Identity => new Quaternion(0f, 0f, 0f, 1f);

        // ---------------- ベクトル ----------------

        /// <summary>長さ。</summary>
        public static float Length(Vector3 v) => (float)Math.Sqrt((double)v.x * v.x + (double)v.y * v.y + (double)v.z * v.z);

        /// <summary>内積。</summary>
        public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;

        /// <summary>外積。</summary>
        public static Vector3 Cross(Vector3 a, Vector3 b) =>
            new Vector3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        /// <summary>正規化する。長さが epsilon 未満なら fallback を返す（Unity の normalized は 1e-5 未満を 0 にするので使わない）。</summary>
        public static Vector3 Normalize(Vector3 v, Vector3 fallback, float epsilon = 1e-12f)
        {
            float len = Length(v);
            if (len < epsilon || float.IsNaN(len)) return fallback;
            return new Vector3(v.x / len, v.y / len, v.z / len);
        }

        /// <summary>正規化する。長さが 0 に近ければ零ベクトル。</summary>
        public static Vector3 Normalize(Vector3 v) => Normalize(v, Vector3.zero);

        /// <summary>v から axis 方向の成分を除く（axis は単位ベクトル）。</summary>
        public static Vector3 RejectFrom(Vector3 v, Vector3 unitAxis) => v - unitAxis * Dot(v, unitAxis);

        /// <summary>v に垂直な単位ベクトルを 1 つ返す（v は 0 でないこと）。</summary>
        public static Vector3 AnyPerpendicular(Vector3 v)
        {
            Vector3 n = Normalize(v, Vector3.up);
            Vector3 other = Math.Abs(n.x) < 0.9f ? new Vector3(1f, 0f, 0f) : new Vector3(0f, 1f, 0f);
            return Normalize(Cross(n, other), new Vector3(0f, 0f, 1f));
        }

        /// <summary>2 つのベクトルのなす角（ラジアン）。</summary>
        public static float AngleBetween(Vector3 a, Vector3 b)
        {
            float la = Length(a), lb = Length(b);
            if (la < 1e-12f || lb < 1e-12f) return 0f;
            // atan2(|a×b|, a·b) は acos より小さな角で精度がよい
            return (float)Math.Atan2(Length(Cross(a, b)), Dot(a, b));
        }

        /// <summary>成分ごとの積。</summary>
        public static Vector3 Scale(Vector3 a, Vector3 b) => new Vector3(a.x * b.x, a.y * b.y, a.z * b.z);

        /// <summary>有限の値だけでできているか。</summary>
        public static bool IsFinite(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        /// <summary>有限の値だけでできているか。</summary>
        public static bool IsFinite(Quaternion q) => IsFinite(q.x) && IsFinite(q.y) && IsFinite(q.z) && IsFinite(q.w);

        private static bool IsFinite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);

        // ---------------- クォータニオン ----------------

        /// <summary>Hamilton 積（a の後に b ではなく、Unity と同じく a * b は「b を回してから a」）。</summary>
        public static Quaternion Mul(Quaternion a, Quaternion b) => new Quaternion(
            a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
            a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z,
            a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x,
            a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);

        /// <summary>ベクトルを回す（q は単位クォータニオン）。</summary>
        public static Vector3 Rotate(Quaternion q, Vector3 v)
        {
            float x2 = q.x * 2f, y2 = q.y * 2f, z2 = q.z * 2f;
            float xx = q.x * x2, yy = q.y * y2, zz = q.z * z2;
            float xy = q.x * y2, xz = q.x * z2, yz = q.y * z2;
            float wx = q.w * x2, wy = q.w * y2, wz = q.w * z2;
            return new Vector3(
                (1f - (yy + zz)) * v.x + (xy - wz) * v.y + (xz + wy) * v.z,
                (xy + wz) * v.x + (1f - (xx + zz)) * v.y + (yz - wx) * v.z,
                (xz - wy) * v.x + (yz + wx) * v.y + (1f - (xx + yy)) * v.z);
        }

        /// <summary>内積。</summary>
        public static float Dot(Quaternion a, Quaternion b) => a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;

        /// <summary>正規化する。0 や NaN なら単位クォータニオン。</summary>
        public static Quaternion Normalize(Quaternion q)
        {
            double m = Math.Sqrt((double)q.x * q.x + (double)q.y * q.y + (double)q.z * q.z + (double)q.w * q.w);
            if (m < 1e-12 || double.IsNaN(m) || double.IsInfinity(m)) return Identity;
            float inv = (float)(1.0 / m);
            return new Quaternion(q.x * inv, q.y * inv, q.z * inv, q.w * inv);
        }

        /// <summary>逆回転（正規化してから共役を取る）。</summary>
        public static Quaternion Inverse(Quaternion q)
        {
            double n = (double)q.x * q.x + (double)q.y * q.y + (double)q.z * q.z + (double)q.w * q.w;
            if (n < 1e-24) return Identity;
            float inv = (float)(1.0 / n);
            return new Quaternion(-q.x * inv, -q.y * inv, -q.z * inv, q.w * inv);
        }

        /// <summary>符号を反転した同じ回転。</summary>
        public static Quaternion Negate(Quaternion q) => new Quaternion(-q.x, -q.y, -q.z, -q.w);

        /// <summary>reference と同じ半球（内積が非負）にそろえる。</summary>
        public static Quaternion SameHemisphere(Quaternion q, Quaternion reference) => Dot(q, reference) < 0f ? Negate(q) : q;

        /// <summary>軸まわりの回転（角度はラジアン。軸は正規化される）。</summary>
        public static Quaternion AngleAxis(float radians, Vector3 axis)
        {
            Vector3 n = Normalize(axis, Vector3.zero);
            if (n.x == 0f && n.y == 0f && n.z == 0f) return Identity;
            double h = radians * 0.5;
            float s = (float)Math.Sin(h);
            return new Quaternion(n.x * s, n.y * s, n.z * s, (float)Math.Cos(h));
        }

        /// <summary>回転角（0..π、ラジアン）と軸に分ける。角度が 0 なら軸は +X。</summary>
        public static void ToAngleAxis(Quaternion q, out float radians, out Vector3 axis)
        {
            q = Normalize(q);
            if (q.w < 0f) q = Negate(q);
            float s = (float)Math.Sqrt(Math.Max(0.0, 1.0 - (double)q.w * q.w));
            radians = 2f * (float)Math.Atan2(s, q.w);
            axis = s < 1e-7f ? new Vector3(1f, 0f, 0f) : new Vector3(q.x / s, q.y / s, q.z / s);
        }

        /// <summary>回転角（0..π、ラジアン）。</summary>
        public static float Angle(Quaternion q)
        {
            q = Normalize(q);
            float w = Math.Abs(q.w);
            float s = (float)Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z);
            return 2f * (float)Math.Atan2(s, w);
        }

        /// <summary>2 つの回転の差の角度（0..π、ラジアン）。</summary>
        public static float Angle(Quaternion a, Quaternion b) => Angle(Mul(Inverse(a), b));

        /// <summary>from を to に向ける最小の回転。逆向きなら垂直な軸まわりに 180°。</summary>
        public static Quaternion FromTo(Vector3 from, Vector3 to)
        {
            Vector3 f = Normalize(from, Vector3.zero);
            Vector3 t = Normalize(to, Vector3.zero);
            if ((f.x == 0f && f.y == 0f && f.z == 0f) || (t.x == 0f && t.y == 0f && t.z == 0f)) return Identity;
            float d = Dot(f, t);
            if (d >= 1f - 1e-7f) return Identity;
            if (d <= -1f + 1e-7f)
            {
                Vector3 axis = AnyPerpendicular(f);
                return new Quaternion(axis.x, axis.y, axis.z, 0f);
            }
            Vector3 c = Cross(f, t);
            // q = (c, 1 + d) を正規化したものは f→t の最小回転
            return Normalize(new Quaternion(c.x, c.y, c.z, 1f + d));
        }

        /// <summary>球面線形補間（最短経路）。</summary>
        public static Quaternion Slerp(Quaternion a, Quaternion b, float t)
        {
            a = Normalize(a);
            b = Normalize(b);
            float cos = Dot(a, b);
            if (cos < 0f)
            {
                b = Negate(b);
                cos = -cos;
            }
            if (cos > 0.9995f)
            {
                return Normalize(new Quaternion(
                    a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t, a.w + (b.w - a.w) * t));
            }
            double theta = Math.Acos(Math.Min(1.0, cos));
            double sin = Math.Sin(theta);
            float wa = (float)(Math.Sin((1.0 - t) * theta) / sin);
            float wb = (float)(Math.Sin(t * theta) / sin);
            return new Quaternion(a.x * wa + b.x * wb, a.y * wa + b.y * wb, a.z * wa + b.z * wb, a.w * wa + b.w * wb);
        }

        /// <summary>単位回転から q への補間（q の回転角を t 倍した回転）。</summary>
        public static Quaternion Fraction(Quaternion q, float t)
        {
            ToAngleAxis(q, out float angle, out Vector3 axis);
            return AngleAxis(angle * t, axis);
        }

        /// <summary>回転角を maxRadians 以下に制限する。</summary>
        public static Quaternion ClampAngle(Quaternion q, float maxRadians)
        {
            ToAngleAxis(q, out float angle, out Vector3 axis);
            if (angle <= maxRadians) return q.w < 0f ? Negate(q) : q;
            return AngleAxis(Math.Max(0f, maxRadians), axis);
        }

        /// <summary>
        /// 正規直交基底（列ベクトル x, y, z）から回転を作る（Shepperd の方法）。
        /// 基底は右手系でなくてもよいが、回転行列として解釈できること。
        /// </summary>
        public static Quaternion FromBasis(Vector3 x, Vector3 y, Vector3 z)
        {
            float m00 = x.x, m10 = x.y, m20 = x.z;
            float m01 = y.x, m11 = y.y, m21 = y.z;
            float m02 = z.x, m12 = z.y, m22 = z.z;
            float trace = m00 + m11 + m22;
            Quaternion q;
            if (trace > 0f)
            {
                float s = (float)Math.Sqrt(trace + 1.0) * 2f;
                q = new Quaternion((m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, 0.25f * s);
            }
            else if (m00 > m11 && m00 > m22)
            {
                float s = (float)Math.Sqrt(1.0 + m00 - m11 - m22) * 2f;
                q = new Quaternion(0.25f * s, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s);
            }
            else if (m11 > m22)
            {
                float s = (float)Math.Sqrt(1.0 + m11 - m00 - m22) * 2f;
                q = new Quaternion((m01 + m10) / s, 0.25f * s, (m12 + m21) / s, (m02 - m20) / s);
            }
            else
            {
                float s = (float)Math.Sqrt(1.0 + m22 - m00 - m11) * 2f;
                q = new Quaternion((m02 + m20) / s, (m12 + m21) / s, 0.25f * s, (m10 - m01) / s);
            }
            return Normalize(q);
        }

        /// <summary>
        /// 主軸 primary と副軸 secondary から作る座標系の回転。primary を X 軸、secondary の垂直成分を Y 軸にする。
        /// secondary が primary と平行なら任意の垂直方向を使う。
        /// </summary>
        public static Quaternion FrameFromAxes(Vector3 primary, Vector3 secondary)
        {
            Vector3 x = Normalize(primary, new Vector3(1f, 0f, 0f));
            Vector3 y = RejectFrom(secondary, x);
            y = Normalize(y, Vector3.zero);
            if (y.x == 0f && y.y == 0f && y.z == 0f) y = AnyPerpendicular(x);
            Vector3 z = Cross(x, y);
            return FromBasis(x, y, z);
        }

        /// <summary>
        /// (fromPrimary, fromSecondary) の座標系を (toPrimary, toSecondary) の座標系に移す回転。
        /// 主軸は正確に一致し、副軸は主軸に垂直な成分が一致する。
        /// </summary>
        public static Quaternion FrameRotation(Vector3 fromPrimary, Vector3 fromSecondary, Vector3 toPrimary, Vector3 toSecondary)
        {
            Quaternion a = FrameFromAxes(fromPrimary, fromSecondary);
            Quaternion b = FrameFromAxes(toPrimary, toSecondary);
            return Normalize(Mul(b, Inverse(a)));
        }

        /// <summary>Quaternion.LookRotation と同じ（forward を +Z、up を +Y に近づける）。</summary>
        public static Quaternion LookRotation(Vector3 forward, Vector3 up)
        {
            Vector3 z = Normalize(forward, new Vector3(0f, 0f, 1f));
            Vector3 x = Normalize(Cross(up, z), Vector3.zero);
            if (x.x == 0f && x.y == 0f && x.z == 0f) x = AnyPerpendicular(z);
            Vector3 y = Cross(z, x);
            return FromBasis(x, y, z);
        }

        /// <summary>
        /// 回転を、unitAxis まわりのツイストと残りのスウィングに分ける（q = swing * twist）。
        /// </summary>
        public static void SwingTwist(Quaternion q, Vector3 unitAxis, out Quaternion swing, out Quaternion twist)
        {
            Vector3 r = new Vector3(q.x, q.y, q.z);
            Vector3 p = unitAxis * Dot(r, unitAxis);
            twist = new Quaternion(p.x, p.y, p.z, q.w);
            double n = (double)twist.x * twist.x + (double)twist.y * twist.y + (double)twist.z * twist.z + (double)twist.w * twist.w;
            if (n < 1e-14)
            {
                twist = Identity;
            }
            else
            {
                twist = Normalize(twist);
            }
            swing = Normalize(Mul(q, Inverse(twist)));
        }

        // ---------------- Euler（Unity の規約: Z → X → Y の順に回す。q = qY * qX * qZ） ----------------

        /// <summary>Quaternion.Euler と同じ（度）。</summary>
        public static Quaternion EulerToQuaternion(Vector3 eulerDegrees)
        {
            Quaternion qx = AngleAxis(eulerDegrees.x * Deg2Rad, new Vector3(1f, 0f, 0f));
            Quaternion qy = AngleAxis(eulerDegrees.y * Deg2Rad, new Vector3(0f, 1f, 0f));
            Quaternion qz = AngleAxis(eulerDegrees.z * Deg2Rad, new Vector3(0f, 0f, 1f));
            return Normalize(Mul(qy, Mul(qx, qz)));
        }

        /// <summary>クォータニオンを Euler（度、各成分 -180..180）にする。</summary>
        public static Vector3 QuaternionToEuler(Quaternion q)
        {
            q = Normalize(q);
            float x = q.x, y = q.y, z = q.z, w = q.w;
            float r12 = 2f * (y * z - x * w);
            float sinX = -r12;
            float ex, ey, ez;
            if (sinX >= 0.99999f || sinX <= -0.99999f)
            {
                // ジンバルロック: Z を 0 にする
                ex = (float)(Math.PI * 0.5) * Math.Sign(sinX);
                float r00 = 1f - 2f * (y * y + z * z);
                float r20 = 2f * (x * z - y * w);
                ey = (float)Math.Atan2(-r20, r00);
                ez = 0f;
            }
            else
            {
                float r02 = 2f * (x * z + y * w);
                float r22 = 1f - 2f * (x * x + y * y);
                float r10 = 2f * (x * y + z * w);
                float r11 = 1f - 2f * (x * x + z * z);
                ex = (float)Math.Asin(Math.Max(-1f, Math.Min(1f, sinX)));
                ey = (float)Math.Atan2(r02, r22);
                ez = (float)Math.Atan2(r10, r11);
            }
            return new Vector3(ex * Rad2Deg, ey * Rad2Deg, ez * Rad2Deg);
        }

        /// <summary>
        /// クォータニオンを Euler（度）にする。2 通りの解と 360° の倍数のずれの中から、reference に最も近いものを選ぶ
        /// （localEulerAnglesRaw のカーブで角度を連続させるため）。
        /// </summary>
        public static Vector3 QuaternionToEuler(Quaternion q, Vector3 referenceDegrees)
        {
            Vector3 a = QuaternionToEuler(q);
            Vector3 b = new Vector3(180f - a.x, a.y + 180f, a.z + 180f);
            a = WrapNear(a, referenceDegrees);
            b = WrapNear(b, referenceDegrees);
            float da = SqrDist(a, referenceDegrees), db = SqrDist(b, referenceDegrees);
            return db < da ? b : a;
        }

        private static float SqrDist(Vector3 a, Vector3 b)
        {
            Vector3 d = a - b;
            return d.x * d.x + d.y * d.y + d.z * d.z;
        }

        private static Vector3 WrapNear(Vector3 v, Vector3 reference) =>
            new Vector3(WrapNear(v.x, reference.x), WrapNear(v.y, reference.y), WrapNear(v.z, reference.z));

        /// <summary>value に 360° の倍数を足して reference に最も近づける。</summary>
        public static float WrapNear(float value, float reference)
        {
            double d = value - reference;
            d -= 360.0 * Math.Round(d / 360.0);
            return (float)(reference + d);
        }
    }
}
