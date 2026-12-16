using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.CameraWork
{
    /// <summary>注視点カメラの要素（P3-CAM-01）。要素ごとに、キーの右の区間へ別々の ease を付けられる。</summary>
    public enum CameraElement
    {
        /// <summary>注視点（XYZ）。</summary>
        Focus = 0,
        /// <summary>注視点からカメラまでの距離。</summary>
        Distance = 1,
        /// <summary>回転（オイラー角、度）。</summary>
        Rotation = 2,
        /// <summary>垂直の視野角（度）。</summary>
        FieldOfView = 3,
    }

    /// <summary>注視点カメラのある時刻の姿勢（注視点、距離、回転、視野角）。</summary>
    [Serializable]
    public struct CameraPose
    {
        public Vector3 Focus;
        public float Distance;
        /// <summary>回転（オイラー角、度）。Quaternion.Euler と同じ順序。</summary>
        public Vector3 Euler;
        public float FieldOfView;

        public CameraPose(Vector3 focus, float distance, Vector3 euler, float fieldOfView)
        {
            Focus = focus;
            Distance = distance;
            Euler = euler;
            FieldOfView = fieldOfView;
        }

        /// <summary>アバターの正面（+Z 向き）から、少し離れて見る既定の姿勢。</summary>
        public static CameraPose Default(Vector3 focus) => new CameraPose(focus, 2.5f, new Vector3(0f, 180f, 0f), 30f);

        public Quaternion Rotation => Quaternion.Euler(Euler);

        /// <summary>カメラの位置（注視点から、回転の後ろ向きに距離だけ離れた点）。</summary>
        public Vector3 Position => Focus - Rotation * Vector3.forward * Distance;

        public static CameraPose Sanitize(CameraPose p)
        {
            p.Distance = Mathf.Clamp(p.Distance, 0.01f, 1000f);
            p.FieldOfView = Mathf.Clamp(p.FieldOfView, 1f, 150f);
            return p;
        }
    }

    /// <summary>
    /// 注視点カメラのドキュメント拡張（P3-CAM-01 の入口。typeId "camera.rig"）。ジャーナルには載るが、アバターのクリップには書き出さない
    /// （カメラは別アセット。撮影と静止画の保存でだけ使う）。
    /// 8 本のスカラーのカーブ（注視点 XYZ、距離、回転 XYZ、視野角）を持ち、キーは常に全カーブの同じ時刻に置く。
    /// 要素ごとの ease は、その要素のカーブのキーの <see cref="Key.Ease"/>（キーの右の区間に掛かる。IM3）。評価は <see cref="Curve.Evaluate"/>。
    /// </summary>
    [Serializable]
    [DenAniTypeId(TypeIdValue)]
    public sealed class CameraRigExtension : IRestorableDocumentExtension
    {
        public const string TypeIdValue = "camera.rig";
        public const int CurrentSchemaVersion = 1;
        public const int ChannelCount = 8;
        public const int ElementCount = 4;

        [SerializeField] private List<Curve> m_Curves = new List<Curve>();

        public CameraRigExtension() { EnsureCurves(); }

        public string TypeId => TypeIdValue;
        public int SchemaVersion => CurrentSchemaVersion;

        /// <summary>要素に属するチャンネルの範囲 [begin, end)。</summary>
        public static void ChannelRange(CameraElement element, out int begin, out int end)
        {
            switch (element)
            {
                case CameraElement.Focus: begin = 0; end = 3; break;
                case CameraElement.Distance: begin = 3; end = 4; break;
                case CameraElement.Rotation: begin = 4; end = 7; break;
                default: begin = 7; end = 8; break;
            }
        }

        private void EnsureCurves()
        {
            if (m_Curves == null) m_Curves = new List<Curve>();
            while (m_Curves.Count < ChannelCount) m_Curves.Add(new Curve());
        }

        /// <summary>キーがあるか。</summary>
        public bool HasKeys => m_Curves.Count > 0 && m_Curves[0].Count > 0;

        public int KeyCount => m_Curves.Count > 0 ? m_Curves[0].Count : 0;

        /// <summary>キーの時刻（秒、昇順）。</summary>
        public IReadOnlyList<float> KeyTimes
        {
            get
            {
                var list = new List<float>();
                if (m_Curves.Count > 0) foreach (var k in m_Curves[0].Keys) list.Add(k.Time);
                return list;
            }
        }

        public float StartTime => HasKeys ? m_Curves[0][0].Time : 0f;
        public float EndTime => HasKeys ? m_Curves[0][m_Curves[0].Count - 1].Time : 0f;

        /// <summary>時刻の姿勢を評価する（キーが無ければ false）。範囲の外は端の値。</summary>
        public bool TryEvaluate(float time, out CameraPose pose)
        {
            pose = default;
            if (!HasKeys) return false;
            float[] v = new float[ChannelCount];
            for (int i = 0; i < ChannelCount; i++) v[i] = m_Curves[i].Evaluate(time);
            pose = CameraPose.Sanitize(new CameraPose(new Vector3(v[0], v[1], v[2]), v[3], new Vector3(v[4], v[5], v[6]), v[7]));
            return true;
        }

        /// <summary>時刻にキーがあるか。</summary>
        public bool HasKeyAt(float time) => HasKeys && m_Curves[0].FindKeyIndex(time, 1e-4f) >= 0;

        /// <summary>時刻のキーの、要素の ease（キーが無ければ None）。</summary>
        public KeyEase GetEase(float time, CameraElement element)
        {
            ChannelRange(element, out int begin, out _);
            int i = m_Curves[begin].FindKeyIndex(time, 1e-4f);
            return i >= 0 ? m_Curves[begin][i].Ease : KeyEase.None;
        }

        /// <summary>
        /// 時刻にキーを打つ（あれば置き換える）。eases は要素ごとの ease（長さ <see cref="ElementCount"/>。null なら既存のキーの ease を保つ）。
        /// </summary>
        public void SetKey(float time, CameraPose pose, KeyEase[] eases = null)
        {
            pose = CameraPose.Sanitize(pose);
            var values = new[] { pose.Focus.x, pose.Focus.y, pose.Focus.z, pose.Distance, pose.Euler.x, pose.Euler.y, pose.Euler.z, pose.FieldOfView };
            var kept = new KeyEase[ElementCount];
            for (int e = 0; e < ElementCount; e++) kept[e] = eases != null && e < eases.Length ? eases[e] : GetEase(time, (CameraElement)e);
            for (int ch = 0; ch < ChannelCount; ch++)
            {
                var key = new Key(time, values[ch]) { Ease = kept[ElementOf(ch)] };
                var curve = m_Curves[ch];
                int index = curve.SetKey(key);
                curve.UpdateTangentsAround(index);
            }
            UnwrapRotation();
        }

        /// <summary>時刻のキーを消す。消せたら true。</summary>
        public bool RemoveKey(float time)
        {
            if (!HasKeyAt(time)) return false;
            foreach (var c in m_Curves)
            {
                int i = c.FindKeyIndex(time, 1e-4f);
                if (i >= 0) { c.RemoveKey(i); c.UpdateAllTangents(); }
            }
            return true;
        }

        /// <summary>時刻のキーの要素の ease を変える。キーが無ければ false。</summary>
        public bool SetEase(float time, CameraElement element, KeyEase ease)
        {
            ChannelRange(element, out int begin, out int end);
            if (!HasKeyAt(time)) return false;
            for (int ch = begin; ch < end; ch++)
            {
                var c = m_Curves[ch];
                int i = c.FindKeyIndex(time, 1e-4f);
                var k = c[i];
                k.Ease = ease;
                c.SetKey(k);
            }
            return true;
        }

        public static int ElementOf(int channel) => channel < 3 ? 0 : channel == 3 ? 1 : channel < 7 ? 2 : 3;

        /// <summary>
        /// 隣り合うキーの回転が 180 度を超えて離れないように、オイラー角を連続にする（回り込みで逆向きに回らないため）。
        /// 値そのものを書き換えるので、キーを打つたびに呼ぶ。
        /// </summary>
        private void UnwrapRotation()
        {
            for (int ch = 4; ch < 7; ch++)
            {
                var c = m_Curves[ch];
                for (int i = 1; i < c.Count; i++)
                {
                    var prev = c[i - 1];
                    var k = c[i];
                    float v = k.Value;
                    while (v - prev.Value > 180f) v -= 360f;
                    while (v - prev.Value < -180f) v += 360f;
                    if (v != k.Value)
                    {
                        k.Value = v;
                        c.SetKey(k);
                    }
                }
                c.UpdateAllTangents();
            }
        }

        public IDocumentExtension CloneDeep()
        {
            var c = new CameraRigExtension();
            c.m_Curves.Clear();
            foreach (var curve in m_Curves) c.m_Curves.Add(curve.Clone());
            c.EnsureCurves();
            return c;
        }

        // ---- ジャーナル（キーは float のビット列。LayerSetExtension と同じ書き方） ----

        public string ToJson()
        {
            var dto = new RigDto();
            foreach (var c in m_Curves)
            {
                var cd = new CurveDto { preWrap = (int)c.PreWrapMode, postWrap = (int)c.PostWrapMode };
                foreach (var k in c.Keys) WriteKey(k, cd.keys);
                dto.curves.Add(cd);
            }
            return JsonUtility.ToJson(dto);
        }

        public void RestoreFromJson(string json, int schemaVersion)
        {
            m_Curves = new List<Curve>();
            if (!string.IsNullOrEmpty(json))
            {
                var dto = JsonUtility.FromJson<RigDto>(json);
                if (dto?.curves != null)
                {
                    for (int n = 0; n < dto.curves.Count && n < ChannelCount; n++)
                    {
                        var cd = dto.curves[n];
                        var keys = new List<Key>();
                        if (cd?.keys != null)
                            for (int i = 0; i + KeyInts <= cd.keys.Count; i += KeyInts) keys.Add(ReadKey(cd.keys, i));
                        m_Curves.Add(new Curve(keys) { PreWrapMode = (WrapMode)(cd?.preWrap ?? 8), PostWrapMode = (WrapMode)(cd?.postWrap ?? 8) });
                    }
                }
            }
            EnsureCurves();
        }

        private const int KeyInts = 15;
        private static int Bits(float v) => BitConverter.ToInt32(BitConverter.GetBytes(v), 0);
        private static float Float(int bits) => BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);

        private static void WriteKey(Key k, List<int> o)
        {
            o.Add(Bits(k.Time)); o.Add(Bits(k.Value)); o.Add(Bits(k.InTangent)); o.Add(Bits(k.OutTangent));
            o.Add(Bits(k.InWeight)); o.Add(Bits(k.OutWeight)); o.Add((int)k.WeightedMode);
            o.Add((int)k.LeftTangentMode); o.Add((int)k.RightTangentMode); o.Add(k.Broken ? 1 : 0);
            o.Add((int)k.Ease.Kind); o.Add(Bits(k.Ease.X1)); o.Add(Bits(k.Ease.Y1)); o.Add(Bits(k.Ease.X2)); o.Add(Bits(k.Ease.Y2));
        }

        private static Key ReadKey(List<int> d, int i)
        {
            var k = new Key(Float(d[i]), Float(d[i + 1]), Float(d[i + 2]), Float(d[i + 3]), Mode(d[i + 7]), Mode(d[i + 8]), d[i + 9] != 0)
            {
                InWeight = Float(d[i + 4]),
                OutWeight = Float(d[i + 5]),
                WeightedMode = (WeightedMode)(d[i + 6] & 3),
            };
            var ek = (EaseKind)d[i + 10];
            k.Ease = ek == EaseKind.None ? KeyEase.None : new KeyEase(ek, Float(d[i + 11]), Float(d[i + 12]), Float(d[i + 13]), Float(d[i + 14]));
            return k;
        }

        private static TangentMode Mode(int v) => v >= 0 && v <= (int)TangentMode.ClampedAuto ? (TangentMode)v : TangentMode.Free;

        [Serializable]
        private sealed class RigDto
        {
            public List<CurveDto> curves = new List<CurveDto>();
        }

        [Serializable]
        private sealed class CurveDto
        {
            public int preWrap = 8;
            public int postWrap = 8;
            public List<int> keys = new List<int>();
        }
    }
}
