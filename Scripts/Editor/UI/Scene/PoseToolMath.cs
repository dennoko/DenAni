using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.IK.Solvers;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>ポーズツールで掴めるものの種類（小さいほど優先。<see cref="PoseToolMath.Pick"/>）。</summary>
    public enum PickKind
    {
        /// <summary>手首・足首の IK エフェクタ（立方体）。</summary>
        IkEffector = 0,
        /// <summary>詳細のハンドル（肘・膝のポール、注視点、腰の IK）。Alt か「詳細ハンドル」のときだけ出る。</summary>
        IkDetail = 1,
        /// <summary>ボーンの点。</summary>
        Bone = 2,
    }

    /// <summary>当たり判定の候補（画面の座標は GUI の座標。y は下向き）。</summary>
    public struct PickCandidate
    {
        public PickKind Kind;
        /// <summary>呼び出し側の番号（ボーンの番号、IK ハンドルの値など）。</summary>
        public int Id;
        /// <summary>画面上の位置（GUI の座標）。</summary>
        public Vector2 Screen;
        /// <summary>当たりの半径（ピクセル）。</summary>
        public float Radius;
        /// <summary>内側の半径（ピクセル）。0 より大きければ輪の形の当たり（中心は外れ。腰の IK ハンドルが Hips の点と重ならないように）。</summary>
        public float InnerRadius;
        /// <summary>カメラからの奥行き（0 以下ならカメラの後ろで、当たらない）。</summary>
        public float Depth;

        public PickCandidate(PickKind kind, int id, Vector2 screen, float radius, float depth, float innerRadius = 0f)
        {
            Kind = kind;
            Id = id;
            Screen = screen;
            Radius = radius;
            Depth = depth;
            InnerRadius = innerRadius;
        }
    }

    /// <summary>
    /// ポーズツールの計算（UI_UX_PLAN.md §4.1）。Scene ビューに依存しない純粋な関数で、EditMode テストで確かめる。
    /// <list type="bullet">
    /// <item><see cref="TrackballDelta"/>: マウスの移動量 → 視点に対する回転</item>
    /// <item><see cref="TryProjectToPlane"/> / <see cref="DragOnCameraPlane"/>: IK エフェクタのドラッグをカメラに平行な平面へ投影</item>
    /// <item><see cref="Pick"/>: 当たり判定の優先順位（IK エフェクタ &gt; 詳細のハンドル &gt; ボーンの点。同じ種類なら近い方）</item>
    /// <item><see cref="IsDrag"/>: クリックとドラッグの区別</item>
    /// <item><see cref="TryRetargetToWristTrackball"/>: Ctrl を押しての手首・足首のドラッグ = ボーンのトラックボール（IM7）</item>
    /// <item><see cref="ResolveHandleFrame"/> / <see cref="ResolveHandleRotationTarget"/>: IK ハンドルの空間（P1-IK-07）と回転ギズモの結果（IM7）</item>
    /// <item><see cref="ResolveBoneStyle"/>: ボーンの点と線の見た目（§4.3 の状態色）</item>
    /// </list>
    /// </summary>
    public static class PoseToolMath
    {
        /// <summary>クリックとドラッグを分ける距離（ピクセル）。</summary>
        public const float DragThresholdPixels = 4f;
        /// <summary>トラックボールの回転の速さ（度 / ピクセル）。</summary>
        public const float TrackballDegreesPerPixel = 0.5f;

        // ---------------- クリックとドラッグ ----------------

        /// <summary>押した位置から threshold ピクセルより動いたらドラッグ（ちょうど threshold はクリックのまま）。</summary>
        public static bool IsDrag(Vector2 downPosition, Vector2 currentPosition, float threshold = DragThresholdPixels)
        {
            return (currentPosition - downPosition).sqrMagnitude > threshold * threshold;
        }

        // ---------------- トラックボール ----------------

        /// <summary>
        /// マウスの移動量（GUI の座標。x は右、y は下）からトラックボールの回転（ワールド）を求める。
        /// 画面の手前にある点がマウスと同じ向きに動く回転: 右へ動かすとカメラの上方向の軸まわり、下へ動かすとカメラの右方向の軸まわり。
        /// 角度は移動量の長さ × degreesPerPixel。移動が無ければ単位回転。
        /// </summary>
        public static Quaternion TrackballDelta(Vector2 guiDelta, Vector3 cameraRight, Vector3 cameraUp, float degreesPerPixel = TrackballDegreesPerPixel)
        {
            float length = guiDelta.magnitude;
            if (length < 1e-6f || degreesPerPixel == 0f) return Quaternion.identity;
            // 手前の点（カメラ側）: 右へ動かす → 上方向の軸まわりに負の向き（Unity の左手系）。下へ動かす → 右方向の軸まわりに負の向き
            var axis = -(cameraUp.normalized * guiDelta.x + cameraRight.normalized * guiDelta.y);
            if (axis.sqrMagnitude < 1e-12f) return Quaternion.identity;
            return Quaternion.AngleAxis(length * degreesPerPixel, axis.normalized);
        }

        /// <summary>
        /// 回転を積み重ねる（ドラッグの途中の移動量を、これまでの回転の後に掛ける）。total は開始からの合計の回転。
        /// </summary>
        public static Quaternion AccumulateTrackball(Quaternion total, Vector2 guiDelta, Vector3 cameraRight, Vector3 cameraUp,
            float degreesPerPixel = TrackballDegreesPerPixel)
        {
            var q = TrackballDelta(guiDelta, cameraRight, cameraUp, degreesPerPixel) * total;
            return Normalize(q);
        }

        // ---------------- 手首のトラックボール（IM7） ----------------

        /// <summary>
        /// 手首・足首の IK エフェクタ（立方体）はボーンの点と位置が重なって、ボーンの点を掴めない。
        /// そこで Ctrl を押している間は、エフェクタを掴む代わりにそのボーンの点を掴む（ドラッグでトラックボール回転）。
        /// candidate が IK エフェクタで ctrl が true、wristBoneIndex が 0 以上なら、ボーンの候補に置き換えて true を返す。
        /// </summary>
        public static bool TryRetargetToWristTrackball(PickCandidate candidate, bool ctrl, int wristBoneIndex, out PickCandidate retargeted)
        {
            retargeted = candidate;
            if (!ctrl || candidate.Kind != PickKind.IkEffector || wristBoneIndex < 0) return false;
            retargeted = new PickCandidate(PickKind.Bone, wristBoneIndex, candidate.Screen, candidate.Radius, candidate.Depth);
            return true;
        }

        // ---------------- IK ハンドルの空間と回転ギズモ（IM7） ----------------

        /// <summary>
        /// ハンドル（移動と回転のギズモ）の向き。space が null なら Unity の「ピボットの向き」（pivotLocal）に従う。
        /// World = 単位回転、Local = ハンドルのボーンの回転、Object = 基準オブジェクトの回転（無ければ World と同じ）。
        /// </summary>
        public static Quaternion ResolveHandleFrame(IkHandleSpace? space, bool pivotLocal, Quaternion handleRotation, Quaternion? objectRotation)
        {
            if (!space.HasValue) return pivotLocal ? handleRotation : Quaternion.identity;
            switch (space.Value)
            {
                case IkHandleSpace.Local: return handleRotation;
                case IkHandleSpace.Object: return objectRotation ?? Quaternion.identity;
                default: return Quaternion.identity;
            }
        }

        /// <summary>
        /// 回転ギズモ（Handles.RotationHandle）の結果から、エフェクタの目標の回転（ワールド）を求める。
        /// ギズモは開始時の表示の向き displayStart で出ているので、ギズモの回転の変化（ワールドの回転）を開始時のエフェクタの回転に掛ける。
        /// </summary>
        public static Quaternion ResolveHandleRotationTarget(Quaternion startRotation, Quaternion displayStart, Quaternion handleRotation)
        {
            var delta = handleRotation * Quaternion.Inverse(displayStart);
            return Normalize(delta * startRotation);
        }

        // ---------------- カメラの平面への投影 ----------------

        /// <summary>
        /// 光線（origin、direction）と平面（planePoint を通り planeNormal に垂直）の交点。平行、または交点が光線の後ろなら false。
        /// </summary>
        public static bool TryProjectToPlane(Vector3 rayOrigin, Vector3 rayDirection, Vector3 planePoint, Vector3 planeNormal, out Vector3 hit)
        {
            hit = planePoint;
            if (planeNormal.sqrMagnitude < 1e-12f || rayDirection.sqrMagnitude < 1e-12f) return false;
            var n = planeNormal.normalized;
            float denom = Vector3.Dot(rayDirection, n);
            if (Mathf.Abs(denom) < 1e-6f) return false;
            float t = Vector3.Dot(planePoint - rayOrigin, n) / denom;
            if (t < 0f) return false;
            hit = rayOrigin + rayDirection * t;
            return true;
        }

        /// <summary>
        /// IK エフェクタのドラッグ先。押したときのエフェクタの位置 startPosition を通り、カメラの前方向に垂直な平面に、
        /// 今の光線を投影し、押したときの光線の投影とのずれ（つかんだ位置のずれ）を引く。投影できなければ startPosition のまま false。
        /// </summary>
        public static bool DragOnCameraPlane(Vector3 startPosition, Vector3 cameraForward, Vector3 startRayOrigin, Vector3 startRayDirection,
            Vector3 rayOrigin, Vector3 rayDirection, out Vector3 target)
        {
            target = startPosition;
            if (!TryProjectToPlane(startRayOrigin, startRayDirection, startPosition, cameraForward, out var startHit)) return false;
            if (!TryProjectToPlane(rayOrigin, rayDirection, startPosition, cameraForward, out var hit)) return false;
            target = startPosition + (hit - startHit);
            return true;
        }

        // ---------------- 当たり判定 ----------------

        /// <summary>
        /// mouse に当たる候補の番号（candidates の添字。無ければ -1）。
        /// 当たり: カメラの前（Depth &gt; 0）で、InnerRadius ≤ 距離 ≤ Radius。
        /// 優先順位: 種類（<see cref="PickKind"/> の小さい方）→ 画面上の距離の近い方 → 奥行きの近い方 → 先の候補。
        /// </summary>
        public static int Pick(IReadOnlyList<PickCandidate> candidates, Vector2 mouse)
        {
            if (candidates == null) return -1;
            int best = -1;
            float bestDistance = 0f;
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (!(c.Depth > 0f) || !(c.Radius > 0f)) continue;
                float d = Vector2.Distance(c.Screen, mouse);
                if (d > c.Radius || d < c.InnerRadius) continue;
                if (best < 0)
                {
                    best = i;
                    bestDistance = d;
                    continue;
                }
                var b = candidates[best];
                if (c.Kind != b.Kind)
                {
                    if (c.Kind < b.Kind)
                    {
                        best = i;
                        bestDistance = d;
                    }
                    continue;
                }
                if (d < bestDistance - 1e-4f || (Mathf.Abs(d - bestDistance) <= 1e-4f && c.Depth < b.Depth))
                {
                    best = i;
                    bestDistance = d;
                }
            }
            return best;
        }

        // ---------------- 状態の見た目 ----------------

        /// <summary>ボーンの点と線の見た目（<see cref="ResolveBoneStyle"/>）。</summary>
        public struct BoneStyle
        {
            /// <summary>点の塗りと線の色。</summary>
            public Color Fill;
            /// <summary>今のフレームにキーがある（点に黄の縁を付ける）。</summary>
            public bool KeyRim;
            /// <summary>点の大きさの倍率（未登録の変更は大きく）。</summary>
            public float Scale;
            /// <summary>線の太さ（ピクセル。未登録の変更は太く）。</summary>
            public float LineThickness;
        }

        /// <summary>
        /// ボーンの状態の見た目（UI_UX_PLAN.md §4.3）: 未登録の変更 = 赤系で太め、選択 = 橙、ロック = 灰、通常 = 水色の半透明。
        /// 今のフレームのキーは塗りとは別に黄の縁で示す（未登録や選択と同時に見えるように）。
        /// </summary>
        public static BoneStyle ResolveBoneStyle(BoneStatus state, bool selected)
        {
            bool pending = (state & BoneStatus.Pending) != 0;
            var style = new BoneStyle
            {
                KeyRim = (state & BoneStatus.KeyedAtCurrentFrame) != 0,
                Scale = pending ? 1.5f : selected ? 1.25f : 1f,
                LineThickness = pending ? 4f : selected ? 3f : 1.5f,
            };
            if (pending) style.Fill = UiColors.Pending;
            else if (selected) style.Fill = UiColors.Selected;
            else if ((state & BoneStatus.Locked) != 0) style.Fill = UiColors.Locked;
            else style.Fill = UiColors.Normal;
            return style;
        }

        private static Quaternion Normalize(Quaternion q)
        {
            float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (m < 1e-8f) return Quaternion.identity;
            return new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
        }
    }
}
