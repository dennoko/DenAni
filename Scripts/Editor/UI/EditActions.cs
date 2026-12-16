using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Window;
using System;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.UI.Scene;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI
{
    /// <summary>
    /// 編集の共通の操作（UI_UX_PLAN.md §4.4、§4.5、§4.7）。ショートカット（<see cref="Scene.DenAniShortcuts"/>）、HUD、ツールバーの入口を一本化する。
    /// どれもセッションと実行環境（null 可。null なら通知はコンソール）を受け取り、セッションが Active でなければ何もしない。
    /// 結果のエラー、警告、通知は <see cref="SessionRuntime.Notify"/> に流す（ウィンドウはステータスバーに出す）。
    /// </summary>
    public static class EditActions
    {
        /// <summary>今のセッションと実行環境（<see cref="SessionService.Current"/> / <see cref="SessionService.CurrentRuntime"/>）。</summary>
        public static EditSession CurrentSession => SessionService.Current;
        public static SessionRuntime CurrentRuntime => SessionService.CurrentRuntime;

        /// <summary>操作できるか（セッションがあり、Active で、実行環境があればそれも Active）。</summary>
        public static bool CanRun(EditSession session, SessionRuntime runtime)
        {
            if (session == null || session.Phase != SessionPhase.Active) return false;
            return runtime == null || runtime.Lifecycle.IsActive;
        }

        // ---------------- キー ----------------

        /// <summary>
        /// K / Shift+K（<see cref="KeyPoseOperation.Run"/>）。scope が <see cref="KeyScope.Default"/> なら作業モードで範囲を決める。Undo 1 件。
        /// 操作できなければ null。
        /// </summary>
        public static OperationResult Key(EditSession session, SessionRuntime runtime, KeyScope scope = KeyScope.Default)
        {
            if (!CanRun(session, runtime)) return null;
            var result = KeyPoseOperation.Run(session, scope);
            Report(runtime, result);
            runtime?.RequestSample();
            return result;
        }

        /// <summary>
        /// Esc: ドラッグ中ならそのドラッグを取り消す（<see cref="SceneDragState"/>、スライダーなどの Interaction）。
        /// そうでなければ未登録の変更を破棄する（Undo できる）。何かしたら true。
        /// </summary>
        public static bool Escape(EditSession session, SessionRuntime runtime)
        {
            if (!CanRun(session, runtime)) return false;
            if (SceneDragState.CancelActive())
            {
                runtime?.RequestSample();
                return true;
            }
            if (session.Overrides.HasInteraction)
            {
                session.Overrides.ClearInteraction();
                runtime?.RequestSample();
                return true;
            }
            var result = DiscardPending(session, runtime);
            return result != null && result.Executed;
        }

        /// <summary>
        /// 未登録の変更（Pending）を破棄する（<see cref="DiscardPendingOperation"/>。Undo 1 件で戻せる）。
        /// 「未登録の変更を破棄しました（Ctrl+Z で戻せます）」を通知する。操作できなければ null。
        /// </summary>
        public static OperationResult DiscardPending(EditSession session, SessionRuntime runtime)
        {
            if (!CanRun(session, runtime)) return null;
            if (runtime != null && ReferenceEquals(runtime.Session, session)) return runtime.DiscardPending();
            var result = DiscardPendingOperation.Run(session);
            Report(runtime, result);
            return result;
        }

        // ---------------- コピーと貼り付け ----------------

        /// <summary>キーのクリップボード（DenAni ウィンドウと Scene ビューのショートカットで共有する）。</summary>
        public static KeyClipboard KeyClipboard { get; } = new KeyClipboard();

        /// <summary>今のフレームのすべてのキーをコピーする（Alt+C）。コピーした数を返す。</summary>
        public static int CopyFrameKeys(EditSession session, SessionRuntime runtime)
        {
            if (!CanRun(session, runtime)) return 0;
            using var context = ClipboardContext(session, runtime);
            return KeyEditCommands.CopyFrame(context, session.Viewport.Time.CurrentFrame);
        }

        /// <summary>コピーしたキーを今のフレームへ貼り付ける（Alt+V）。貼り付けたら true。</summary>
        public static bool PasteFrameKeys(EditSession session, SessionRuntime runtime)
        {
            if (!CanRun(session, runtime)) return false;
            using var context = ClipboardContext(session, runtime);
            return KeyEditCommands.PasteAtPlayhead(context);
        }

        private static PanelContext ClipboardContext(EditSession session, SessionRuntime runtime) =>
            new PanelContext(session, runtime, message => runtime?.Notify(new ValidationIssue(ValidationSeverity.Info, "ui.keys", message)), KeyClipboard);

        // ---------------- 時間 ----------------

        /// <summary>再生 / 停止（Space）。</summary>
        public static bool TogglePlay(EditSession session, SessionRuntime runtime)
        {
            if (!CanRun(session, runtime)) return false;
            var time = session.Viewport.Time;
            time.SetPlaying(!time.IsPlaying);
            return true;
        }

        /// <summary>delta フレーム動かす（, / .）。0 より前には行かない。</summary>
        public static bool StepFrame(EditSession session, SessionRuntime runtime, int delta)
        {
            if (!CanRun(session, runtime)) return false;
            var time = session.Viewport.Time;
            int target = Math.Max(0, time.CurrentFrame + delta);
            if (target == time.CurrentFrame) return false;
            time.SetFrame(target);
            return true;
        }

        /// <summary>
        /// 前（direction &lt; 0）/ 次（direction &gt; 0）のキーへ（Alt+, / Alt+.）。対象トラックは <see cref="KeyNavigation.ResolveTargetTracks(ViewportState)"/>。
        /// キーが無ければ false。
        /// </summary>
        public static bool JumpToKey(EditSession session, SessionRuntime runtime, int direction)
        {
            if (!CanRun(session, runtime) || direction == 0) return false;
            var tracks = KeyNavigation.ResolveTargetTracks(session.Viewport);
            int frame = session.Viewport.Time.CurrentFrame;
            var target = direction < 0
                ? KeyNavigation.FindPreviousKeyFrame(session.Document, frame, tracks)
                : KeyNavigation.FindNextKeyFrame(session.Document, frame, tracks);
            if (!target.HasValue) return false;
            session.Viewport.Time.SetFrame(target.Value);
            return true;
        }

        /// <summary>中間フレームへ（/。<see cref="KeyNavigation.FindMiddle"/>）。行き先が無ければ false。</summary>
        public static bool JumpToMiddle(EditSession session, SessionRuntime runtime)
        {
            if (!CanRun(session, runtime)) return false;
            var tracks = KeyNavigation.ResolveTargetTracks(session.Viewport);
            var target = KeyNavigation.FindMiddleFrame(session.Document, session.Viewport.Time.CurrentFrame, tracks);
            if (!target.HasValue) return false;
            session.Viewport.Time.SetFrame(target.Value);
            return true;
        }

        // ---------------- ポーズ ----------------

        /// <summary>今のフレームのポーズを左右反転する（M。オートキー ON ならキー、OFF なら仮ポーズ）。</summary>
        public static OperationResult Mirror(EditSession session, SessionRuntime runtime)
        {
            if (!CanRun(session, runtime)) return null;
            var result = MirrorOperation.MirrorCurrentFrame(session, DenAniUserPrefs.AutoKey);
            Report(runtime, result);
            runtime?.RequestSample();
            return result;
        }

        // ---------------- 接地 ----------------

        /// <summary>足を接地する（足首を地面と平行に、足の裏を地面の高さに。オートキー ON ならキー、OFF なら未登録の変更）。</summary>
        public static OperationResult PlantFoot(EditSession session, SessionRuntime runtime, GroundFoot foot)
        {
            if (!CanRun(session, runtime)) return null;
            var result = GroundingOperation.PlantFoot(session, foot, DenAniUserPrefs.AutoKey);
            Report(runtime, result);
            runtime?.RequestSample();
            return result;
        }

        /// <summary>いちばん低い足の裏が地面の高さになるように全身を上下に動かす（Shift+G）。動かした量を通知する。</summary>
        public static OperationResult GroundBody(EditSession session, SessionRuntime runtime)
        {
            if (!CanRun(session, runtime)) return null;
            var result = GroundingOperation.GroundBody(session, DenAniUserPrefs.AutoKey, out float delta);
            Report(runtime, result);
            if (result.Success && result.CommittedChannels.Count > 0)
                Notify(runtime, new ValidationIssue(ValidationSeverity.Info, "op.ground.moved", "op.ground.moved", delta * 100f));
            runtime?.RequestSample();
            return result;
        }

        /// <summary>
        /// 選んでいるボーンが脚（太もも・すね・足首・つま先）ならその足を接地し、そうでなければ全身の高さを地面に合わせる（G）。
        /// </summary>
        public static OperationResult Ground(EditSession session, SessionRuntime runtime)
        {
            if (!CanRun(session, runtime)) return null;
            if (GroundingOperation.TryGetFootOfBone(session.Viewport.Selection.ActiveHumanBone, out var foot)) return PlantFoot(session, runtime, foot);
            return GroundBody(session, runtime);
        }

        // ---------------- モード・保存 ----------------

        /// <summary>作業モードを切り替える（Tab）。新しいモードを通知する。操作できなければ null。</summary>
        public static WorkMode? ToggleWorkMode(EditSession session, SessionRuntime runtime)
        {
            if (!CanRun(session, runtime)) return null;
            var mode = session.Viewport.ToggleWorkMode();
            string name = UiText.Get("workMode." + mode);
            Notify(runtime, new ValidationIssue(ValidationSeverity.Info, "workMode.changed", "workMode.changed", name));
            runtime?.RequestSample();
            return mode;
        }

        /// <summary>
        /// ブロッキングの階段表示（キーの間を補間せず前のキーのまま表示する）を切り替える。ユーザー設定にも覚える（次のセッションの初期値）。
        /// 新しい値を通知する。操作できなければ null。
        /// </summary>
        public static bool? ToggleStepInBlocking(EditSession session, SessionRuntime runtime)
        {
            if (!CanRun(session, runtime)) return null;
            bool value = !session.Viewport.StepInBlocking;
            session.Viewport.SetStepInBlocking(value);
            DenAniUserPrefs.StepInBlocking = value;
            Notify(runtime, new ValidationIssue(ValidationSeverity.Info, value ? "ui.status.stepOn" : "ui.status.stepOff", value ? "ui.status.stepOn" : "ui.status.stepOff"));
            runtime?.RequestSample();
            return value;
        }

        /// <summary>保存する（Ctrl+S。DenAni ウィンドウの文脈だけ）。操作できなければ null。</summary>
        public static SessionSaveResult Save(EditSession session, SessionRuntime runtime)
        {
            if (runtime == null || !CanRun(session, runtime)) return null;
            var result = runtime.Save();
            if (result.Success) Notify(runtime, new ValidationIssue(ValidationSeverity.Info, "ui.status.saved", "ui.status.saved"));
            else Notify(runtime, new ValidationIssue(ValidationSeverity.Warning, result.ErrorKey ?? "save.failed", result.ErrorKey ?? "save.failed"));
            return result;
        }

        // ---------------- 通知 ----------------

        /// <summary>結果のエラー、警告、通知を流す（エラーと通知は Info、警告は Warning）。</summary>
        public static void Report(SessionRuntime runtime, OperationResult result)
        {
            if (result == null) return;
            if (!string.IsNullOrEmpty(result.ErrorKey))
            {
                Notify(runtime, new ValidationIssue(ValidationSeverity.Info, result.ErrorKey, result.ErrorKey, result.ErrorArgs));
                return;
            }
            foreach (var w in result.Warnings) Notify(runtime, w);
            foreach (var n in result.Notices) Notify(runtime, new ValidationIssue(ValidationSeverity.Info, n, n));
        }

        private static void Notify(SessionRuntime runtime, ValidationIssue issue)
        {
            if (issue == null) return;
            if (runtime != null) runtime.Notify(issue);
            else Debug.Log("[DenAni] " + issue.Message);
        }
    }
}
