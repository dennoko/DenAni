using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Common.UI
{
    /// <summary>
    /// 機能固有の色。ウィンドウ全体で意味を共有する色は <c>UiColors</c> に置く。
    /// ユーザーが変えられる設定の既定値（オニオンスキン、軌跡）は各設定クラスにある。
    /// </summary>
    public static class FeatureColors
    {
        // ---- レイヤー ----
        public static readonly Color LayerWeightTrack = new Color(0f, 0f, 0f, 0.35f);
        public static readonly Color LayerWeightFill = new Color(0.35f, 0.65f, 1f, 1f);
        public static readonly Color LayerStatusActive = new Color(0.55f, 0.85f, 0.55f, 1f);
        public static readonly Color LayerStatusInactive = new Color(0.9f, 0.7f, 0.35f, 1f);

        // ---- ポーズ集 ----
        public static readonly Color PoseCardSelected = new Color(0.35f, 0.65f, 1f, 1f);
        public static readonly Color PoseCardBorder = new Color(1f, 1f, 1f, 0.15f);
        public static readonly Color PoseCardImage = new Color(0f, 0f, 0f, 0.2f);

        // ---- 全身 IK ----
        public static readonly Color FbikChain = new Color(0.3f, 0.8f, 1f, 1f);
        public static readonly Color FbikHandle = new Color(1f, 0.6f, 0.1f, 1f);
        public static readonly Color FbikActive = new Color(1f, 0.9f, 0.2f, 1f);
        public static readonly Color FbikPinned = new Color(0.4f, 1f, 0.6f, 0.6f);

        // ---- 軌跡 ----
        public static readonly Color TrailKeyOutline = new Color(0f, 0f, 0f, 0.8f);

        // ---- カメラ ----
        public static readonly Color CameraGizmo = new Color(0.4f, 0.85f, 1f, 1f);
    }
}
