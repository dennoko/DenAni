using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.CameraWork
{
    /// <summary>カメラと撮影（IM12）の文字列。<see cref="FeaturesL10n.RegisterAll"/> から呼ぶ。</summary>
    internal static class CameraL10n
    {
        public static void Register()
        {
            void R(string k, string ja, string en) => L10n.Register(k, ja, en);

            R("features.panel.camera", "カメラ・撮影", "Camera & Capture");
            R("features.panel.camera.tooltip",
                "カメラと撮影: 注視点カメラのキーを打ち、Play Mode で連番画像や動画を出力します。今のフレームを背景透過の静止画にもできます",
                "Camera & Capture: set focus-point camera keys, then render an image sequence or video in Play Mode. You can also save the current frame as a transparent still.");
            R("features.camera.help",
                "カメラのキーはクリップとは別（アバターのクリップには書き出されません）。ジャーナルには保存されます。",
                "Camera keys are separate from the clip (they are not written into the avatar clip). They are saved in the journal.");

            R("features.camera.section.rig", "注視点カメラ", "Focus-point Camera");
            R("features.camera.section.preview", "プレビュー", "Preview");
            R("features.camera.section.capture", "連番の撮影", "Sequence Capture");
            R("features.camera.section.still", "静止画", "Still Image");

            R("features.camera.focus", "注視点", "Focus Point");
            R("features.camera.focus.tooltip", "カメラが見る点（ワールド座標）", "The point the camera looks at (world space).");
            R("features.camera.distance", "距離", "Distance");
            R("features.camera.distance.tooltip", "注視点からカメラまでの距離（メートル）", "Distance from the focus point to the camera (meters).");
            R("features.camera.rotation", "回転", "Rotation");
            R("features.camera.rotation.tooltip", "カメラの向き（オイラー角、度）。Y 180 でアバターの正面から見ます", "Camera orientation (Euler angles, degrees). Y 180 looks at the avatar from the front.");
            R("features.camera.fov", "視野角", "Field of View");
            R("features.camera.fov.tooltip", "垂直の視野角（度）", "Vertical field of view (degrees).");

            R("features.camera.ease.focus", "緩急: 注視点", "Ease: Focus");
            R("features.camera.ease.focus.tooltip", "このキーから次のキーまでの、注視点の動きの緩急", "Easing of the focus point from this key to the next.");
            R("features.camera.ease.distance", "緩急: 距離", "Ease: Distance");
            R("features.camera.ease.distance.tooltip", "このキーから次のキーまでの、距離の変化の緩急", "Easing of the distance from this key to the next.");
            R("features.camera.ease.rotation", "緩急: 回転", "Ease: Rotation");
            R("features.camera.ease.rotation.tooltip", "このキーから次のキーまでの、回転の緩急", "Easing of the rotation from this key to the next.");
            R("features.camera.ease.fov", "緩急: 視野角", "Ease: FOV");
            R("features.camera.ease.fov.tooltip", "このキーから次のキーまでの、視野角の変化の緩急", "Easing of the field of view from this key to the next.");

            R("features.camera.setKey", "キーを打つ", "Set Key");
            R("features.camera.setKey.tooltip", "上の値で、今のフレームにカメラのキーを打ちます", "Set a camera key at the current frame with the values above.");
            R("features.camera.keyFromScene", "Scene の視点でキー", "Key from Scene View");
            R("features.camera.keyFromScene.tooltip", "今の Scene ビューの視点（注視点、距離、回転、視野角）で、今のフレームにキーを打ちます", "Set a key at the current frame from the Scene view (pivot, distance, rotation, FOV).");
            R("features.camera.removeKey", "キーを削除", "Remove Key");
            R("features.camera.removeKey.tooltip", "今のフレームのカメラのキーを消します", "Remove the camera key at the current frame.");
            R("features.camera.noSceneView", "Scene ビューが見つかりません", "No Scene view found");
            R("features.camera.noKeys", "カメラのキーがありません", "There are no camera keys");
            R("features.camera.keyCount", "カメラのキー: {0}", "Camera keys: {0}");
            R("features.camera.onKey", "（今のフレームにキーあり）", "(key at this frame)");

            R("features.camera.gizmo", "Scene にギズモを表示", "Show Gizmo in Scene");
            R("features.camera.gizmo.tooltip", "カメラの錐台、注視点、経路、キーの位置を Scene ビューに描きます", "Draw the camera frustum, focus point, path and key positions in the Scene view.");
            R("features.camera.gamePreview", "Game ビューで確認", "Preview in Game View");
            R("features.camera.gamePreview.tooltip", "Game ビューにカメラの映像を映します（Game ビューを開きます）", "Show the camera in the Game view (opens the Game view).");
            R("features.camera.alignScene", "Scene をカメラに合わせる", "Align Scene to Camera");
            R("features.camera.alignScene.tooltip", "Scene ビューの視点を、今のフレームのカメラに合わせます", "Move the Scene view to the camera at the current frame.");

            R("features.camera.width", "幅（px）", "Width (px)");
            R("features.camera.width.tooltip", "出力する画像の幅", "Width of the output image.");
            R("features.camera.height", "高さ（px）", "Height (px)");
            R("features.camera.height.tooltip", "出力する画像の高さ", "Height of the output image.");
            R("features.camera.folder", "出力先フォルダ", "Output Folder");
            R("features.camera.folder.tooltip", "画像の保存先（Assets からの相対）。連番はこの下に、クリップ名と日時のフォルダを作ります", "Where images are saved (relative to the project). A folder named after the clip and time is created for sequences.");
            R("features.camera.transparent", "背景を透過にする", "Transparent Background");
            R("features.camera.transparent.tooltip", "背景を透明にした PNG にします（Recorder の動画では無視されることがあります）", "Make the background transparent in the PNG (a Recorder video may ignore this).");
            R("features.camera.avatarOnly", "アバターだけを撮る", "Avatar Only");
            R("features.camera.avatarOnly.tooltip", "アバター以外（床や背景のオブジェクト）を写さずに撮ります。OFF なら Scene 全体を撮ります（自前の PNG の出力のみ）", "Render only the avatar, without other objects. When off, the whole scene is rendered (own PNG output only).");
            R("features.camera.useRecorder", "Unity Recorder を使う", "Use Unity Recorder");
            R("features.camera.useRecorder.tooltip", "Unity Recorder パッケージがあるとき、それで出力します。使えないときは連番 PNG にします", "Output with the Unity Recorder package when installed. Falls back to PNG sequence if unavailable.");
            R("features.camera.movie", "動画（MP4）にする", "Record as Video (MP4)");
            R("features.camera.movie.tooltip", "Recorder で連番画像でなく MP4 の動画にします", "Record an MP4 video instead of an image sequence (Recorder only).");
            R("features.camera.noRecorder", "Unity Recorder は入っていません。連番の PNG で出力します。", "Unity Recorder is not installed. Output will be a PNG sequence.");
            R("features.camera.warmup", "ウォームアップ（フレーム）", "Warm-up Frames");
            R("features.camera.warmup.tooltip", "撮り始める前に、最初のポーズで揺れもの（PhysBone）を落ち着かせるフレーム数", "Frames to hold the first pose so physics (PhysBones) settle before capturing.");
            R("features.camera.start", "撮影を開始", "Start Capture");
            R("features.camera.start.tooltip", "Play Mode に入り、クリップの全フレームを 1 枚ずつ出力します。終わると編集に戻ります", "Enter Play Mode and render every frame of the clip. Editing resumes when it ends.");
            R("features.camera.cancel", "中止", "Cancel");
            R("features.camera.cancel.tooltip", "撮影をやめて Play Mode を出ます", "Stop capturing and leave Play Mode.");
            R("features.camera.rec.waiting", "Play Mode の準備中…", "Preparing Play Mode...");
            R("features.camera.rec.progress", "撮影中: {0} / {1} フレーム", "Capturing: {0} / {1} frames");
            R("features.camera.rec.done", "完了: {0} 枚を {1} に保存しました", "Done: saved {0} frames to {1}");
            R("features.camera.rec.cancelled", "撮影を中止しました", "Capture cancelled");
            R("features.camera.rec.interrupted", "撮影が途中で終わりました", "Capture ended early");
            R("features.camera.rec.failed", "撮影に失敗しました", "Capture failed");

            R("features.camera.saveStill", "今のフレームを PNG で保存", "Save Current Frame as PNG");
            R("features.camera.saveStill.tooltip", "今のフレームを、上のサイズと設定で PNG にします。カメラのキーがあればそのカメラで、無ければアバターに合わせた構図で撮ります", "Save the current frame as a PNG with the size and options above. Uses the camera keys if any, otherwise a framing fitted to the avatar.");
            R("features.camera.stillSaved", "保存しました: {0}", "Saved: {0}");
            R("features.camera.stillFailed", "静止画を保存できませんでした", "Could not save the still image");

            R("camera.err.noAvatar", "アバターが見つかりません", "Avatar not found");
            R("camera.err.noKeys", "カメラのキーを 1 つ以上打ってください", "Set at least one camera key");
        }
    }
}
