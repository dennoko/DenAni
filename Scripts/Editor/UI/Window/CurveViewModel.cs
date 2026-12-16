using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>縦軸の範囲の決め方。</summary>
    public enum CurveFitMode
    {
        /// <summary>表示中のすべてのカーブに合わせる（既定）。</summary>
        Auto = 0,
        /// <summary>選んだキーに合わせる（F）。</summary>
        Selection = 1,
        /// <summary>手動（ホイールのズーム、パンのあと）。</summary>
        Manual = 2,
    }

    /// <summary>カーブビューに重ねて描く 1 本のトラック。</summary>
    public sealed class CurveTrackView
    {
        public TrackId Id;
        public IReadOnlyTrack Track;
        public Color Color;
        public TrackValueMap Map;
        public string Title;
        /// <summary>候補の中での並び順（色の割り当て）。</summary>
        public int Index;
    }

    /// <summary>ドラッグ中の操作の種類。</summary>
    public enum CurveDragKind
    {
        None = 0,
        /// <summary>選んだキーの移動（時間と値）。離したときに 1 件のコマンドにする。</summary>
        Keys = 1,
        /// <summary>矩形選択。</summary>
        Marquee = 2,
        /// <summary>接線ハンドル（ドラッグ中は同じ interactionId で実行する）。</summary>
        Tangent = 3,
        /// <summary>表示のパン（中ボタン、Alt+ドラッグ）。</summary>
        Pan = 4,
    }

    /// <summary>キーの接線ハンドル（描画と当たり判定に使う）。</summary>
    public struct CurveHandle
    {
        public CurveTrackView Track;
        public KeyRef Key;
        public int KeyIndex;
        public bool IsOut;
        public Vector2 KeyPosition;
        public Vector2 Position;
    }

    /// <summary>
    /// カーブビューの状態（表示するトラック、縦軸、ドラッグ中の値）。描画（<see cref="CurveView"/>）と入力（<see cref="CurveInputHandler"/>）が共有する。
    /// IM3（区間のイーズ）や IM10（描画の間引き）はここのデータを使う: <see cref="Tracks"/>（色と値の対応つき）、<see cref="Axis"/>、
    /// <see cref="Scale"/>、<see cref="Fps"/>、<see cref="Handles"/>。
    /// </summary>
    public sealed class CurveViewModel
    {
        /// <summary>カーブを描くときの横方向の標本の間隔（ピクセル）。IM10 で間引くときはここを変える。</summary>
        public float SampleStepPixels = 2f;

        private readonly List<TrackId> m_Ids = new List<TrackId>();
        private readonly List<TrackId> m_Candidates = new List<TrackId>();
        private readonly List<CurveTrackView> m_Tracks = new List<CurveTrackView>();
        private readonly List<CurveHandle> m_Handles = new List<CurveHandle>();
        private float m_Min = -1f, m_Max = 1f;

        public CurveViewModel(TimelineScale scale)
        {
            Scale = scale ?? throw new ArgumentNullException(nameof(scale));
        }

        public TimelineScale Scale { get; }
        public float Fps { get; private set; } = 30f;
        public Vector2 PlotSize { get; private set; }
        public CurveFitMode FitMode { get; set; } = CurveFitMode.Auto;
        public CurveAxis Axis => new CurveAxis(m_Min, m_Max, PlotSize.y);
        /// <summary>表示中のトラック（ソロと非表示を反映済み）。</summary>
        public IReadOnlyList<CurveTrackView> Tracks => m_Tracks;
        /// <summary>凡例の候補（非表示のものも含む）。</summary>
        public IReadOnlyList<TrackId> Candidates => m_Candidates;
        /// <summary>選んだキーの接線ハンドル（最後に <see cref="Update"/> したときのもの）。</summary>
        public IReadOnlyList<CurveHandle> Handles => m_Handles;
        public float PixelsPerSecond => Scale.PixelsPerFrame * Fps;

        // ---- ドラッグ中の状態（描画のプレビュー） ----

        public CurveDragKind Drag { get; set; }
        /// <summary>キーのドラッグの移動量（フレーム）。</summary>
        public int DragFrames { get; set; }
        /// <summary>キーのドラッグの移動量（表示値）。</summary>
        public float DragDisplayValue { get; set; }
        /// <summary>矩形選択の範囲（プロットの座標）。</summary>
        public Rect Marquee { get; set; }
        /// <summary>縦軸の範囲を固定する（ドラッグ中に範囲が動くと操作しにくいため）。</summary>
        public bool FreezeRange { get; set; }

        /// <summary>表示値で見た縦軸の範囲を直接設定する（手動に切り替える）。</summary>
        public void SetRange(float min, float max)
        {
            m_Min = min;
            m_Max = max;
            FitMode = CurveFitMode.Manual;
        }

        public bool TryGetTrack(TrackId id, out CurveTrackView view)
        {
            foreach (var t in m_Tracks) if (t.Id == id) { view = t; return true; }
            view = null;
            return false;
        }

        /// <summary>
        /// 表示するトラック、縦軸、ハンドルを更新する（描画のたびと、ポインターを押したときに呼ぶ）。
        /// </summary>
        public void Update(IReadOnlyClipDocument document, ViewportState viewport, Vector2 plotSize)
        {
            PlotSize = plotSize;
            m_Tracks.Clear();
            m_Handles.Clear();
            if (document == null || viewport == null) return;
            Fps = document.FrameRate;
            var state = viewport.CurveView;
            state.ResolveCandidates(document, viewport.Selection, m_Candidates);
            state.ResolveVisible(document, viewport.Selection, m_Ids);
            foreach (var id in m_Ids)
            {
                if (!document.TryGetTrack(id, out var track)) continue;
                m_Tracks.Add(new CurveTrackView
                {
                    Id = id,
                    Track = track,
                    Index = m_Candidates.IndexOf(id),
                    Color = UiColors.ForCurve(Mathf.Max(0, m_Candidates.IndexOf(id))),
                    Map = CurveViewMath.ComputeMap(track.Channel, track.Curve, state.Normalize),
                    Title = TrackListModel.GetTrackTitle(track.Channel),
                });
            }
            if (!FreezeRange)
            {
                if (FitMode == CurveFitMode.Auto) FitToCurvesCached(document, plotSize.x, state.Normalize);
                else if (FitMode == CurveFitMode.Selection && !FitToSelection(viewport.Selection)) FitToCurvesCached(document, plotSize.x, state.Normalize);
            }
            CollectHandles(viewport.Selection);
        }

        // 縦軸のフィットの入力（IM10）。同じ入力なら前回の範囲をそのまま使う（描画のたびに全カーブを走査しない）
        private bool m_FitKeyValid;
        private long m_FitRevision;
        private IReadOnlyClipDocument m_FitDocument;
        private float m_FitFirst, m_FitPpf, m_FitWidth, m_FitFps;
        private int m_FitIdsHash;
        private bool m_FitNormalize;
        private float m_FitMin, m_FitMax;

        private void FitToCurvesCached(IReadOnlyClipDocument document, float width, bool normalize)
        {
            int idsHash = m_Tracks.Count;
            foreach (var t in m_Tracks) idsHash = idsHash * 31 + t.Id.GetHashCode();
            if (m_FitKeyValid && ReferenceEquals(m_FitDocument, document) && m_FitRevision == document.Revision && m_FitFirst == Scale.FirstFrame && m_FitPpf == Scale.PixelsPerFrame &&
                m_FitWidth == width && m_FitFps == Fps && m_FitIdsHash == idsHash && m_FitNormalize == normalize)
            {
                m_Min = m_FitMin;
                m_Max = m_FitMax;
                return;
            }
            FitToCurves(width);
            m_FitKeyValid = true;
            m_FitDocument = document; m_FitRevision = document.Revision; m_FitFirst = Scale.FirstFrame; m_FitPpf = Scale.PixelsPerFrame;
            m_FitWidth = width; m_FitFps = Fps; m_FitIdsHash = idsHash; m_FitNormalize = normalize;
            m_FitMin = m_Min; m_FitMax = m_Max;
        }

        /// <summary>
        /// 重ねて描くカーブの本数に応じた、横方向の標本の間隔（ピクセル）。本数が多いほど粗くする（上限は 4 倍。IM10）。
        /// 8 本までは <see cref="SampleStepPixels"/> のまま。
        /// </summary>
        public float EffectiveSampleStepPixels(int trackCount)
        {
            float scale = Mathf.Clamp(trackCount / 8f, 1f, 4f);
            return Mathf.Max(1f, SampleStepPixels) * scale;
        }

        /// <summary>表示中のカーブすべてに縦軸を合わせる。</summary>
        public void FitToCurves(float width)
        {
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var t in m_Tracks)
            {
                var curve = t.Track.Curve;
                foreach (var k in curve.Keys) Include(ref min, ref max, t.Map.ToDisplay(k.Value));
                for (float x = 0f; x <= width; x += 8f)
                {
                    float v = curve.Evaluate(CurveViewMath.XToTime(Scale, x, Fps));
                    if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                    Include(ref min, ref max, t.Map.ToDisplay(v));
                }
            }
            CurveViewMath.PadRange(ref min, ref max);
            m_Min = min;
            m_Max = max;
        }

        /// <summary>選んだキー（表示中のトラックのもの）に縦軸を合わせる。合わせるキーが無ければ false。</summary>
        public bool FitToSelection(SelectionState selection)
        {
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            bool any = false;
            foreach (var r in selection.Keys)
            {
                if (!TryGetTrack(r.Track, out var t)) continue;
                int i = t.Track.Curve.FindKeyIndex(r.Time);
                if (i < 0) continue;
                Include(ref min, ref max, t.Map.ToDisplay(t.Track.Curve[i].Value));
                any = true;
            }
            if (!any) return false;
            CurveViewMath.PadRange(ref min, ref max, 0.25f);
            m_Min = min;
            m_Max = max;
            return true;
        }

        private static void Include(ref float min, ref float max, float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return;
            if (v < min) min = v;
            if (v > max) max = v;
        }

        private void CollectHandles(SelectionState selection)
        {
            if (selection.Keys.Count == 0 || selection.Keys.Count > 64) return;
            var axis = Axis;
            float pps = PixelsPerSecond;
            foreach (var r in selection.Keys)
            {
                if (!TryGetTrack(r.Track, out var t)) continue;
                var curve = t.Track.Curve;
                int i = curve.FindKeyIndex(r.Time);
                if (i < 0) continue;
                var key = curve[i];
                var kp = CurveViewMath.KeyPosition(Scale, axis, t.Map, key, Fps);
                if (i > 0) AddHandle(t, r, i, false, key, kp, curve[i - 1].Time, axis, pps);
                if (i < curve.Count - 1) AddHandle(t, r, i, true, key, kp, curve[i + 1].Time, axis, pps);
            }
        }

        private void AddHandle(CurveTrackView t, KeyRef r, int index, bool isOut, Key key, Vector2 kp, float neighborTime, CurveAxis axis, float pps)
        {
            float slope = isOut ? key.OutTangent : key.InTangent;
            bool weighted = isOut ? key.IsOutWeighted : key.IsInWeighted;
            float? weightDx = null;
            if (weighted)
            {
                float w = isOut ? key.OutWeight : key.InWeight;
                weightDx = Mathf.Abs(neighborTime - key.Time) * pps * w;
            }
            var off = CurveViewMath.HandleOffset(slope, isOut, t.Map, axis, pps, CurveViewMath.HandleLength, weightDx);
            if (!off.HasValue) return;
            m_Handles.Add(new CurveHandle { Track = t, Key = r, KeyIndex = index, IsOut = isOut, KeyPosition = kp, Position = kp + off.Value });
        }

        /// <summary>キーのピクセル座標（ドラッグ中なら選んだキーはプレビューの位置）。</summary>
        public Vector2 GetKeyPosition(CurveTrackView t, Key key, bool selected)
        {
            var p = CurveViewMath.KeyPosition(Scale, Axis, t.Map, key, Fps);
            if (selected && Drag == CurveDragKind.Keys)
            {
                p.x += DragFrames * Scale.PixelsPerFrame;
                p.y -= DragDisplayValue * Axis.PixelsPerValue;
            }
            return p;
        }
    }
}
