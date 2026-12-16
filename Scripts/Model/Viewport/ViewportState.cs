using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Viewport
{
    /// <summary>
    /// DenAni 独自の選択状態（Unity の Selection とは同期しない）。トラック、キー、ボーンを持つ。
    /// </summary>
    [Serializable]
    public sealed class SelectionState
    {
        /// <summary>Humanoid ボーンが選ばれていないことを表す値。</summary>
        public const int NoHumanBone = -1;

        [SerializeField] private List<TrackId> m_Tracks = new List<TrackId>();
        [SerializeField] private List<KeyRef> m_Keys = new List<KeyRef>();
        [SerializeField] private List<string> m_BonePaths = new List<string>();
        [SerializeField] private int m_ActiveHumanBone = NoHumanBone;

        /// <summary>選択が変わったとき。</summary>
        public event Action Changed;

        public IReadOnlyList<TrackId> Tracks => m_Tracks;
        public IReadOnlyList<KeyRef> Keys => m_Keys;
        /// <summary>選んだボーン（アバタールートからのパス）。</summary>
        public IReadOnlyList<string> BonePaths => m_BonePaths;
        /// <summary>操作対象の Humanoid ボーン（HumanBodyBones の値。無ければ -1）。</summary>
        public int ActiveHumanBone => m_ActiveHumanBone;
        public bool IsEmpty => m_Tracks.Count == 0 && m_Keys.Count == 0 && m_BonePaths.Count == 0 && m_ActiveHumanBone == NoHumanBone;

        public bool IsTrackSelected(TrackId id) => m_Tracks.Contains(id);
        public bool IsKeySelected(KeyRef key) => m_Keys.Contains(key);

        /// <summary>トラックの選択を置き換える。</summary>
        public void SetTracks(IEnumerable<TrackId> tracks)
        {
            m_Tracks.Clear();
            if (tracks != null) foreach (var t in tracks) if (!m_Tracks.Contains(t)) m_Tracks.Add(t);
            RaiseChanged();
        }

        public void AddTrack(TrackId id)
        {
            if (m_Tracks.Contains(id)) return;
            m_Tracks.Add(id);
            RaiseChanged();
        }

        public void RemoveTrack(TrackId id)
        {
            if (m_Tracks.Remove(id)) RaiseChanged();
        }

        public void ToggleTrack(TrackId id)
        {
            if (!m_Tracks.Remove(id)) m_Tracks.Add(id);
            RaiseChanged();
        }

        /// <summary>キーの選択を置き換える。</summary>
        public void SetKeys(IEnumerable<KeyRef> keys)
        {
            m_Keys.Clear();
            if (keys != null) foreach (var k in keys) if (!m_Keys.Contains(k)) m_Keys.Add(k);
            RaiseChanged();
        }

        public void AddKey(KeyRef key)
        {
            if (m_Keys.Contains(key)) return;
            m_Keys.Add(key);
            RaiseChanged();
        }

        public void RemoveKey(KeyRef key)
        {
            if (m_Keys.Remove(key)) RaiseChanged();
        }

        public void ClearKeys()
        {
            if (m_Keys.Count == 0) return;
            m_Keys.Clear();
            RaiseChanged();
        }

        /// <summary>ボーンの選択を置き換える。</summary>
        public void SetBones(IEnumerable<string> paths, int activeHumanBone = NoHumanBone)
        {
            m_BonePaths.Clear();
            if (paths != null) foreach (var p in paths) if (p != null && !m_BonePaths.Contains(p)) m_BonePaths.Add(p);
            m_ActiveHumanBone = activeHumanBone;
            RaiseChanged();
        }

        public void ClearBones() => SetBones(null);

        public void Clear()
        {
            if (IsEmpty) return;
            m_Tracks.Clear();
            m_Keys.Clear();
            m_BonePaths.Clear();
            m_ActiveHumanBone = NoHumanBone;
            RaiseChanged();
        }

        /// <summary>ドキュメントに無いトラックと、そのキーの選択を外す（Undo の後など）。</summary>
        public void PruneMissing(IReadOnlyClipDocument document)
        {
            if (document == null) return;
            int removed = m_Tracks.RemoveAll(t => document.IndexOfTrack(t) < 0);
            removed += m_Keys.RemoveAll(k =>
                !document.TryGetTrack(k.Track, out var track) || track.Curve.FindKeyIndex(k.Time) < 0);
            if (removed > 0) RaiseChanged();
        }

        private void RaiseChanged() => Changed?.Invoke();
    }

    /// <summary>時刻と再生の状態。</summary>
    [Serializable]
    public sealed class TimeState
    {
        [SerializeField] private int m_CurrentFrame;
        [SerializeField] private bool m_IsPlaying;
        [SerializeField] private bool m_Loop = true;
        [SerializeField] private bool m_HasPlayRange;
        [SerializeField] private int m_PlayRangeStart;
        [SerializeField] private int m_PlayRangeEnd;
        [SerializeField] private float m_PlaybackSpeed = 1f;
        [SerializeField] private bool m_PreviewEnabled = true;

        /// <summary>状態が変わったとき。</summary>
        public event Action Changed;

        /// <summary>現在のフレーム（0 以上）。</summary>
        public int CurrentFrame => m_CurrentFrame;
        public bool IsPlaying => m_IsPlaying;
        public bool Loop => m_Loop;
        public bool HasPlayRange => m_HasPlayRange;
        public int PlayRangeStart => m_PlayRangeStart;
        public int PlayRangeEnd => m_PlayRangeEnd;
        public float PlaybackSpeed => m_PlaybackSpeed;
        /// <summary>プレビューを有効にしているか（P1-PRV-06）。</summary>
        public bool PreviewEnabled => m_PreviewEnabled;

        /// <summary>現在の時刻（秒）。</summary>
        public float GetCurrentTime(float frameRate) => FrameMath.FrameToTime(m_CurrentFrame, frameRate);

        /// <summary>フレームを設定する（0..maxFrame に制限する。maxFrame が負なら上限なし）。変わったら true。</summary>
        public bool SetFrame(int frame, int maxFrame = -1)
        {
            if (frame < 0) frame = 0;
            if (maxFrame >= 0 && frame > maxFrame) frame = maxFrame;
            if (frame == m_CurrentFrame) return false;
            m_CurrentFrame = frame;
            RaiseChanged();
            return true;
        }

        public void SetPlaying(bool playing)
        {
            if (m_IsPlaying == playing) return;
            m_IsPlaying = playing;
            RaiseChanged();
        }

        public void SetLoop(bool loop)
        {
            if (m_Loop == loop) return;
            m_Loop = loop;
            RaiseChanged();
        }

        /// <summary>再生範囲を設定する（start &gt; end なら入れ替える）。</summary>
        public void SetPlayRange(int start, int end)
        {
            if (start > end) (start, end) = (end, start);
            if (start < 0) start = 0;
            if (end < 0) end = 0;
            m_HasPlayRange = true;
            m_PlayRangeStart = start;
            m_PlayRangeEnd = end;
            RaiseChanged();
        }

        public void ClearPlayRange()
        {
            if (!m_HasPlayRange) return;
            m_HasPlayRange = false;
            RaiseChanged();
        }

        public void SetPlaybackSpeed(float speed)
        {
            if (!(speed > 0f) || float.IsInfinity(speed)) throw new ArgumentOutOfRangeException(nameof(speed));
            if (m_PlaybackSpeed.Equals(speed)) return;
            m_PlaybackSpeed = speed;
            RaiseChanged();
        }

        public void SetPreviewEnabled(bool enabled)
        {
            if (m_PreviewEnabled == enabled) return;
            m_PreviewEnabled = enabled;
            RaiseChanged();
        }

        /// <summary>再生範囲（無ければ 0..lengthFrames）。</summary>
        public void GetEffectiveRange(int lengthFrames, out int start, out int end)
        {
            if (m_HasPlayRange)
            {
                start = Math.Min(m_PlayRangeStart, lengthFrames);
                end = Math.Min(m_PlayRangeEnd, lengthFrames);
            }
            else
            {
                start = 0;
                end = lengthFrames;
            }
        }

        private void RaiseChanged() => Changed?.Invoke();
    }

    /// <summary>トラック一覧の表示フィルタ。</summary>
    [Serializable]
    public sealed class ViewFilter
    {
        [SerializeField] private string m_SearchText = string.Empty;
        [SerializeField] private bool m_ShowHumanoid = true;
        [SerializeField] private bool m_ShowGeneric = true;
        [SerializeField] private bool m_ShowPassthrough = true;
        [SerializeField] private bool m_OnlySelected;

        public event Action Changed;

        public string SearchText { get => m_SearchText ?? string.Empty; set { if (SearchText == (value ?? "")) return; m_SearchText = value ?? ""; Changed?.Invoke(); } }
        public bool ShowHumanoid { get => m_ShowHumanoid; set { if (m_ShowHumanoid == value) return; m_ShowHumanoid = value; Changed?.Invoke(); } }
        public bool ShowGeneric { get => m_ShowGeneric; set { if (m_ShowGeneric == value) return; m_ShowGeneric = value; Changed?.Invoke(); } }
        public bool ShowPassthrough { get => m_ShowPassthrough; set { if (m_ShowPassthrough == value) return; m_ShowPassthrough = value; Changed?.Invoke(); } }
        public bool OnlySelected { get => m_OnlySelected; set { if (m_OnlySelected == value) return; m_OnlySelected = value; Changed?.Invoke(); } }

        /// <summary>トラックを表示するか（検索文字列は ChannelId の文字列表現に対する大文字小文字を区別しない部分一致）。</summary>
        public bool Matches(IReadOnlyTrack track, SelectionState selection = null)
        {
            if (track == null) return false;
            if (track.Passthrough && !m_ShowPassthrough) return false;
            if (track.Channel.IsHumanoid ? !m_ShowHumanoid : !m_ShowGeneric) return false;
            if (m_OnlySelected && selection != null && !selection.IsTrackSelected(track.Id)) return false;
            var text = SearchText;
            if (text.Length > 0 && track.Channel.ToStableString().IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        }
    }

    /// <summary>
    /// カーブビューの表示の状態（IM1。トラックの選択とは別に保持する）。
    /// 表示するトラック = 固定（<see cref="Pinned"/>）があればそれ、無ければ選んだトラックと選んだキーのトラック。
    /// そこから非表示（<see cref="Hidden"/>）を除き、ソロがあればそのトラックだけにする（<see cref="ResolveVisible"/>）。
    /// </summary>
    [Serializable]
    public sealed class CurveViewState
    {
        /// <summary>一度に重ねて描くトラックの上限（描画の負荷のため）。</summary>
        public const int MaxVisibleTracks = 32;

        [SerializeField] private List<TrackId> m_Pinned = new List<TrackId>();
        [SerializeField] private List<TrackId> m_Hidden = new List<TrackId>();
        [SerializeField] private TrackId m_Solo;
        [SerializeField] private bool m_Normalize;

        /// <summary>表示の状態が変わったとき。</summary>
        public event Action Changed;

        /// <summary>固定したトラック（空なら選択に従う）。</summary>
        public IReadOnlyList<TrackId> Pinned => m_Pinned;
        /// <summary>凡例で非表示にしたトラック。</summary>
        public IReadOnlyList<TrackId> Hidden => m_Hidden;
        /// <summary>ソロのトラック（無ければ無効な ID）。</summary>
        public TrackId Solo => m_Solo;
        /// <summary>トラックごとに値を正規化して重ねるか（Muscle は元から -1〜1 なのでそのまま）。</summary>
        public bool Normalize => m_Normalize;

        public bool IsHidden(TrackId id) => m_Hidden.Contains(id);

        public void SetNormalize(bool value)
        {
            if (m_Normalize == value) return;
            m_Normalize = value;
            Changed?.Invoke();
        }

        /// <summary>表示中のトラックを固定する（空なら固定を解除して選択に従う）。</summary>
        public void SetPinned(IEnumerable<TrackId> tracks)
        {
            m_Pinned.Clear();
            if (tracks != null) foreach (var t in tracks) if (t.IsValid && !m_Pinned.Contains(t)) m_Pinned.Add(t);
            Changed?.Invoke();
        }

        public void SetHidden(TrackId id, bool hidden)
        {
            if (!id.IsValid) return;
            bool changed = hidden ? AddUnique(m_Hidden, id) : m_Hidden.Remove(id);
            if (changed) Changed?.Invoke();
        }

        public void ToggleHidden(TrackId id) => SetHidden(id, !m_Hidden.Contains(id));

        /// <summary>ソロを設定する（無効な ID で解除）。同じトラックを指定すると解除する。</summary>
        public void ToggleSolo(TrackId id)
        {
            m_Solo = m_Solo == id ? default : id;
            Changed?.Invoke();
        }

        public void ClearSolo()
        {
            if (!m_Solo.IsValid) return;
            m_Solo = default;
            Changed?.Invoke();
        }

        /// <summary>非表示とソロを戻す。</summary>
        public void ResetVisibility()
        {
            if (m_Hidden.Count == 0 && !m_Solo.IsValid) return;
            m_Hidden.Clear();
            m_Solo = default;
            Changed?.Invoke();
        }

        /// <summary>
        /// 凡例に出す候補（非表示のものも含む。固定または選択のトラックのうちドキュメントにあるもの。ドキュメントの並び順、上限 <see cref="MaxVisibleTracks"/>）を result に入れる。
        /// </summary>
        public void ResolveCandidates(IReadOnlyClipDocument document, SelectionState selection, List<TrackId> result)
        {
            result.Clear();
            if (document == null) return;
            var wanted = new HashSet<TrackId>();
            if (m_Pinned.Count > 0) foreach (var t in m_Pinned) wanted.Add(t);
            else if (selection != null)
            {
                foreach (var t in selection.Tracks) wanted.Add(t);
                foreach (var k in selection.Keys) wanted.Add(k.Track);
            }
            foreach (var track in document.Tracks)
            {
                if (!wanted.Contains(track.Id)) continue;
                result.Add(track.Id);
                if (result.Count >= MaxVisibleTracks) break;
            }
        }

        /// <summary>表示するトラックを result に入れる（候補から非表示を除き、ソロがあればそのトラックだけ）。</summary>
        public void ResolveVisible(IReadOnlyClipDocument document, SelectionState selection, List<TrackId> result)
        {
            ResolveCandidates(document, selection, result);
            result.RemoveAll(t => m_Hidden.Contains(t));
            if (m_Solo.IsValid && result.Contains(m_Solo))
            {
                result.Clear();
                result.Add(m_Solo);
            }
        }

        private static bool AddUnique(List<TrackId> list, TrackId id)
        {
            if (list.Contains(id)) return false;
            list.Add(id);
            return true;
        }
    }

    /// <summary>
    /// ビューと操作の状態（コマンドの外で UI、ツール、オペレーションが変更する）。ドメインリロードをまたいで保持する。
    /// </summary>
    [Serializable]
    public sealed class ViewportState
    {
        [SerializeField] private SelectionState m_Selection = new SelectionState();
        [SerializeField] private TimeState m_Time = new TimeState();
        [SerializeField] private ChannelOverrideBuffer m_Overrides = new ChannelOverrideBuffer();
        [SerializeField] private ViewFilter m_Filter = new ViewFilter();
        [SerializeField] private PinState m_Pins = new PinState();
        [SerializeField] private CurveViewState m_CurveView = new CurveViewState();
        // 既定は仕上げ（従来の挙動）。新しいセッションでは SessionService がユーザー設定の既定値を入れる
        [SerializeField] private WorkMode m_WorkMode = WorkMode.Refine;
        // ブロッキングでキーの間を補間せず前のキーのまま表示するか（既定は補間する。新しいセッションでは SessionService がユーザー設定の値を入れる）
        [SerializeField] private bool m_StepInBlocking;

        public SelectionState Selection => m_Selection ?? (m_Selection = new SelectionState());
        public TimeState Time => m_Time ?? (m_Time = new TimeState());
        public ChannelOverrideBuffer Overrides => m_Overrides ?? (m_Overrides = new ChannelOverrideBuffer());
        public ViewFilter Filter => m_Filter ?? (m_Filter = new ViewFilter());
        /// <summary>ピン止めした関節。</summary>
        public PinState Pins => m_Pins ?? (m_Pins = new PinState());
        /// <summary>カーブビューの表示の状態（表示するトラックの集合、ソロ、正規化）。</summary>
        public CurveViewState CurveView => m_CurveView ?? (m_CurveView = new CurveViewState());

        /// <summary>作業モードが変わったとき。</summary>
        public event Action WorkModeChanged;

        /// <summary>作業モード（UI_UX_PLAN.md §4.5）。ドキュメントには影響しない。</summary>
        public WorkMode WorkMode => m_WorkMode;

        /// <summary>評価の仕方（<see cref="IsStepEvaluation"/>）が変わるかもしれない設定が変わったとき（<see cref="SetStepInBlocking"/>）。</summary>
        public event Action StepInBlockingChanged;

        /// <summary>
        /// ブロッキングでキーの間を補間せず、前のキーのポーズのまま表示するか（階段表示。既定 false = ブロッキングでも補間する）。
        /// 仕上げではいつも補間する。
        /// </summary>
        public bool StepInBlocking => m_StepInBlocking;

        /// <summary>プレビューと基準ポーズをステップ評価するか（ブロッキングで、階段表示を選んでいるとき）。</summary>
        public bool IsStepEvaluation => m_WorkMode == WorkMode.Blocking && m_StepInBlocking;

        /// <summary>ブロッキングの階段表示を設定する。変わったら true（<see cref="StepInBlockingChanged"/> を発行する）。</summary>
        public bool SetStepInBlocking(bool value)
        {
            if (m_StepInBlocking == value) return false;
            m_StepInBlocking = value;
            StepInBlockingChanged?.Invoke();
            return true;
        }

        /// <summary>作業モードを設定する。変わったら true（<see cref="WorkModeChanged"/> を発行する）。</summary>
        public bool SetWorkMode(WorkMode mode)
        {
            if (mode != WorkMode.Blocking && mode != WorkMode.Refine) throw new ArgumentOutOfRangeException(nameof(mode));
            if (m_WorkMode == mode) return false;
            m_WorkMode = mode;
            WorkModeChanged?.Invoke();
            return true;
        }

        /// <summary>ブロッキングと仕上げを切り替え、新しいモードを返す。</summary>
        public WorkMode ToggleWorkMode()
        {
            SetWorkMode(m_WorkMode == WorkMode.Blocking ? WorkMode.Refine : WorkMode.Blocking);
            return m_WorkMode;
        }
    }
}
