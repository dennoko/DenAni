using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Panels;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>ステータスバーのヒントを決めるための状態（<see cref="StatusHints"/>）。</summary>
    public struct StatusHintState
    {
        public bool HasSession;
        /// <summary>セッションが中断中（Play Mode など）。</summary>
        public bool Suspended;
        public bool Playing;
        /// <summary>未登録の変更のチャンネルの数。</summary>
        public int PendingCount;
        /// <summary>ドキュメントにキーが 1 つでもあるか。</summary>
        public bool HasKeys;
        public WorkMode Mode;
        /// <summary>中割りが使えるか（仕上げで、前後にキーがある）。</summary>
        public bool CanInbetween;
    }

    /// <summary>
    /// ステータスバーの「次の操作」のヒント（UI_UX_PLAN.md §3 P-4、§4.7）。純粋な関数。
    /// 優先順位: セッション無し &gt; 中断中 &gt; 再生中 &gt; 未登録の変更 &gt; キーが無い（空の状態のガイド）&gt; 作業モードごとのヒント。
    /// 通知（Notify）は <see cref="NotificationSeconds"/> の間、ヒントより優先する（<see cref="Choose"/>）。
    /// </summary>
    public static class StatusHints
    {
        /// <summary>通知をヒントより優先して出す時間（秒）。</summary>
        public const double NotificationSeconds = 4.0;

        /// <summary>状態に応じたヒント。</summary>
        public static string GetHint(StatusHintState s)
        {
            if (!s.HasSession) return UiText.Get("ui.hint.noSession");
            if (s.Suspended) return UiText.Get("ui.hint.suspended");
            if (s.Playing) return UiText.Get("ui.hint.playing");
            if (s.PendingCount > 0) return UiText.Format("ui.hint.pending", s.PendingCount);
            if (!s.HasKeys) return UiText.Get("ui.timeline.emptyGuide");
            if (s.Mode == WorkMode.Blocking) return UiText.Get("ui.hint.blocking");
            return UiText.Get(s.CanInbetween ? "ui.hint.refineBetween" : "ui.hint.refine");
        }

        /// <summary>出す文: 通知が新しければ通知、そうでなければヒント。notificationAge は通知からの経過秒。</summary>
        public static string Choose(string notification, double notificationAge, string hint)
        {
            if (!string.IsNullOrEmpty(notification) && notificationAge >= 0 && notificationAge < NotificationSeconds) return notification;
            return hint ?? string.Empty;
        }

        /// <summary>セッションの今の状態を集める。</summary>
        public static StatusHintState Capture(EditSession session, SessionRuntime runtime)
        {
            var s = new StatusHintState { HasSession = session != null };
            if (session == null) return s;
            s.Suspended = runtime != null && runtime.Lifecycle.IsSuspended;
            s.Playing = session.Viewport.Time.IsPlaying;
            s.PendingCount = BoneStateQuery.For(session).PendingChannelCount;
            s.HasKeys = HasAnyKey(session);
            s.Mode = session.Viewport.WorkMode;
            s.CanInbetween = PosePanel.CanInbetween(session, out _);
            return s;
        }

        /// <summary>ドキュメントにキーが 1 つでもあるか。</summary>
        public static bool HasAnyKey(EditSession session)
        {
            if (session?.Document == null) return false;
            foreach (var t in session.Document.Tracks)
                if (t.Curve.Count > 0) return true;
            return false;
        }
    }

    /// <summary>
    /// 作業モードに連動する表示の規則（UI_UX_PLAN.md §4.5）。
    /// <list type="bullet">
    /// <item>ブロッキング: トラックを畳む（まとめ行とグループの行が中心）、カーブビューを閉じる</item>
    /// <item>仕上げ: トラックを展開する、カーブビューを開く</item>
    /// <item>ユーザーが手で開閉したら、作業モードを切り替えるまではその選択を優先する（切り替えたら既定に戻す）</item>
    /// </list>
    /// </summary>
    public static class WorkModeViewRules
    {
        /// <summary>ユーザーの選択が無いことを表す値。</summary>
        public const int NoChoice = -1;

        /// <summary>作業モードの既定のカーブビューの開閉。</summary>
        public static bool DefaultCurveOpen(WorkMode mode) => mode == WorkMode.Refine;

        /// <summary>作業モードの既定のトラックの展開。</summary>
        public static bool DefaultTracksExpanded(WorkMode mode) => mode == WorkMode.Refine;

        /// <summary>カーブビューを開くか（userChoice: <see cref="NoChoice"/> / 0 = 閉じる / 1 = 開く）。</summary>
        public static bool IsCurveOpen(WorkMode mode, int userChoice) => userChoice == NoChoice ? DefaultCurveOpen(mode) : userChoice == 1;
    }

    /// <summary>ツールバーの保存の状態の点（色と説明）。</summary>
    public static class SaveIndicator
    {
        public static readonly Color SavedColor = new Color(0.35f, 0.8f, 0.4f, 1f);

        /// <summary>保存の状態から色と説明のキーを決める。中断中は灰色。</summary>
        public static Color GetColor(SaveStatus status, bool suspended)
        {
            if (suspended) return UiColors.Locked;
            switch (status)
            {
                case SaveStatus.Saved: return SavedColor;
                case SaveStatus.Waiting: return UiColors.Keyed;
                case SaveStatus.Unsaved: return UiColors.Pending;
                default: return UiColors.Selected; // 自動保存の停止中
            }
        }

        /// <summary>状態の説明（ツールチップ）。</summary>
        public static string GetTooltip(SaveStatus status, bool suspended, string suspendedReason = null)
        {
            string text = Core.Localization.L10n.Get("save.status." + status.ToString().ToLowerInvariant());
            string tip = UiText.Format("ui.toolbar.saveState.tooltip", text);
            if (suspended) tip = UiText.Get("lifecycle.suspended") + (string.IsNullOrEmpty(suspendedReason) ? string.Empty : " (" + suspendedReason + ")") + "\n" + tip;
            return tip;
        }
    }

    /// <summary>ルーラーに出すキーの間隔（UI_UX_PLAN.md §4.6）。</summary>
    public static class RulerIntervals
    {
        /// <summary>間隔の数字を出すのに要る最小の幅（ピクセル）。</summary>
        public const float MinPixels = 22f;

        /// <summary>
        /// 昇順のキーのフレームから、隣り合うキーの組（数字を出すもの）を返す。
        /// 間隔のピクセル（(to - from) × pixelsPerFrame）が minPixels より狭い組は出さない（詰まるズームでは省略）。
        /// </summary>
        public static List<(int from, int to)> Compute(IReadOnlyList<int> sortedFrames, float pixelsPerFrame, float minPixels = MinPixels)
        {
            var result = new List<(int, int)>();
            if (sortedFrames == null) return result;
            for (int i = 1; i < sortedFrames.Count; i++)
            {
                int a = sortedFrames[i - 1], b = sortedFrames[i];
                if (b <= a) continue;
                if ((b - a) * pixelsPerFrame < minPixels) continue;
                result.Add((a, b));
            }
            return result;
        }
    }
}
