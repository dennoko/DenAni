using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>カーブビューのメニューの項目（Label の "/" は入れ子のメニュー）。</summary>
    public sealed class CurveMenuItem
    {
        public string Key;
        public string Label;
        public bool Enabled = true;
        public bool Checked;
        public bool Separator;
        public Action Invoke;
    }

    /// <summary>
    /// カーブビューの入力（ポインター、ホイール、キー、メニュー）。<see cref="CurveViewModel"/> を更新し、編集は <see cref="KeyEditCommands"/> /
    /// <see cref="KeyOperations"/> を <see cref="PanelContext"/> 経由で呼ぶ（1 操作 1 Undo。接線のドラッグは同じ interactionId でまとめる）。
    /// <list type="bullet">
    /// <item>左ドラッグ: ハンドル → 接線の編集（Shift で重み）、キー → 選択と移動（Shift で縦横のどちらかに拘束）、空き → 矩形選択（Shift で追加、Ctrl で反転）。クリックで再生ヘッドの移動</item>
    /// <item>中ボタン、Alt+ドラッグ: パン。ホイール: 縦ズーム、Ctrl+ホイール: 横ズーム、Shift+ホイール: 横スクロール</item>
    /// <item>F: 選んだキーにフィット、Home: 自動フィット、Delete: 削除、Shift+T: 接線モードのメニュー、右クリック: メニュー</item>
    /// </list>
    /// IM3（区間のイーズ）で入力を足すときは、<see cref="PointerDownHook"/> に「イーズのパネルなどが先に処理するか」を返す関数を付ける。
    /// </summary>
    public sealed class CurveInputHandler
    {
        private const float DragThreshold = 3f;

        private readonly PanelContext m_Context;
        private readonly CurveViewModel m_Model;
        private readonly VisualElement m_Plot;
        private readonly InlinePrompt m_Prompt;
        private readonly Action m_Repaint;

        private Vector2 m_Down;
        private bool m_Moved;
        private bool m_Additive;
        private bool m_Toggle;
        private bool m_ClickedSelectedKey;
        private KeyRef m_ClickedKey;
        private List<KeyRef> m_BaseSelection;
        private int m_ActivePointer = -1;
        private int m_ActiveButton;

        // 接線のドラッグ
        private CurveHandle m_Handle;
        private string m_InteractionId;
        private float m_SegmentWidth;

        // パン
        private Vector2 m_PanLast;

        public CurveInputHandler(PanelContext context, CurveViewModel model, VisualElement plot, InlinePrompt prompt, Action repaint)
        {
            m_Context = context ?? throw new ArgumentNullException(nameof(context));
            m_Model = model ?? throw new ArgumentNullException(nameof(model));
            m_Plot = plot ?? throw new ArgumentNullException(nameof(plot));
            m_Prompt = prompt;
            m_Repaint = repaint ?? (() => { });
        }

        /// <summary>
        /// 左ボタンを押したとき、既定の処理より先に呼ぶ（IM3 のイーズのパネルなど）。true を返すと既定の処理をしない。
        /// 引数はプロットの座標。
        /// </summary>
        public Func<Vector2, bool> PointerDownHook { get; set; }

        private PanelContext Ctx => m_Context;

        private void UpdateModel()
        {
            var size = m_Plot.contentRect.size;
            if (float.IsNaN(size.x) || size.x <= 0f || size.y <= 0f) size = new Vector2(Mathf.Max(1f, size.x), Mathf.Max(1f, size.y));
            m_Model.Update(Ctx.EditDocument, Ctx.Session?.Viewport, size);
        }

        // ---------------- ポインター ----------------

        public void OnPointerDown(PointerDownEvent e)
        {
            var session = Ctx.Session;
            if (session == null || m_ActivePointer >= 0) return;
            UpdateModel();
            var p = (Vector2)e.localPosition;
            m_Down = p;
            m_Moved = false;
            m_ActiveButton = e.button;
            m_Additive = e.shiftKey;
            m_Toggle = e.actionKey || e.ctrlKey;

            if (e.button == 2 || (e.button == 0 && e.altKey))
            {
                BeginDrag(e, CurveDragKind.Pan);
                m_PanLast = p;
                m_Model.FreezeRange = true;
                return;
            }
            var sel = session.Viewport.Selection;
            if (e.button == 1)
            {
                // 右クリック: 選んでいないキーの上なら、それを選んでからメニューを出す
                if (TryHitKey(p, out var rr, out _) && !sel.IsKeySelected(rr)) sel.SetKeys(new List<KeyRef> { rr });
                return;
            }
            if (e.button != 0) return;
            if (PointerDownHook != null && PointerDownHook(p)) { e.StopPropagation(); return; }

            // 接線ハンドル
            foreach (var h in m_Model.Handles)
            {
                if (Vector2.Distance(h.Position, p) > CurveViewMath.HandleHitRadius) continue;
                m_Handle = h;
                m_InteractionId = "tan-" + Guid.NewGuid().ToString("N");
                var curve = h.Track.Track.Curve;
                int ni = h.IsOut ? h.KeyIndex + 1 : h.KeyIndex - 1;
                m_SegmentWidth = ni >= 0 && ni < curve.Count ? Mathf.Abs(curve[ni].Time - curve[h.KeyIndex].Time) * m_Model.PixelsPerSecond : 0f;
                m_Model.FreezeRange = true;
                BeginDrag(e, CurveDragKind.Tangent);
                return;
            }

            // キー
            if (TryHitKey(p, out var key, out var trackView))
            {
                bool selected = sel.IsKeySelected(key);
                m_ClickedKey = key;
                m_ClickedSelectedKey = false;
                if (m_Additive || m_Toggle)
                {
                    if (selected) sel.RemoveKey(key);
                    else sel.AddKey(key);
                    if (selected) { e.StopPropagation(); return; }
                }
                else if (!selected) sel.SetKeys(new List<KeyRef> { key });
                else m_ClickedSelectedKey = sel.Keys.Count > 1;
                m_Model.FreezeRange = true;
                m_Model.DragFrames = 0;
                m_Model.DragDisplayValue = 0f;
                m_DragAxis = 0;
                m_PrimaryMap = trackView.Map;
                BeginDrag(e, CurveDragKind.Keys);
                return;
            }

            // 空き: 矩形選択（動かさなければクリック）
            m_BaseSelection = new List<KeyRef>(sel.Keys);
            m_Model.FreezeRange = true;
            BeginDrag(e, CurveDragKind.Marquee);
        }

        private int m_DragAxis; // 0 = 未定、1 = 横のみ、2 = 縦のみ（Shift のとき）
        private TrackValueMap m_PrimaryMap;

        private void BeginDrag(PointerDownEvent e, CurveDragKind kind)
        {
            m_Model.Drag = kind;
            m_ActivePointer = e.pointerId;
            m_Plot.CapturePointer(e.pointerId);
            e.StopPropagation();
            m_Repaint();
        }

        public void OnPointerMove(PointerMoveEvent e)
        {
            if (m_Model.Drag == CurveDragKind.None || e.pointerId != m_ActivePointer || !m_Plot.HasPointerCapture(e.pointerId)) return;
            var p = (Vector2)e.localPosition;
            if (!m_Moved && Vector2.Distance(p, m_Down) >= DragThreshold) m_Moved = true;
            if (!m_Moved) return;
            switch (m_Model.Drag)
            {
                case CurveDragKind.Keys: MoveKeys(p, e.shiftKey); break;
                case CurveDragKind.Marquee:
                    m_Model.Marquee = CurveViewMath.RectFromPoints(m_Down, p);
                    break;
                case CurveDragKind.Tangent: DragTangent(p, e.shiftKey); break;
                case CurveDragKind.Pan: Pan(p); break;
            }
            m_Repaint();
        }

        public void OnPointerUp(PointerUpEvent e)
        {
            if (m_Model.Drag == CurveDragKind.None || e.pointerId != m_ActivePointer) return;
            if (m_Plot.HasPointerCapture(e.pointerId)) m_Plot.ReleasePointer(e.pointerId);
            Finish(commit: true, (Vector2)e.localPosition);
        }

        /// <summary>ポインターのキャプチャを失ったとき（コミットせずに終える）。</summary>
        public void OnCaptureOut()
        {
            if (m_Model.Drag != CurveDragKind.None) Finish(commit: false, m_Down);
        }

        private void Finish(bool commit, Vector2 p)
        {
            var kind = m_Model.Drag;
            int frames = m_Model.DragFrames;
            float display = m_Model.DragDisplayValue;
            var map = m_PrimaryMap;
            m_Model.Drag = CurveDragKind.None;
            m_Model.FreezeRange = false;
            m_Model.DragFrames = 0;
            m_Model.DragDisplayValue = 0f;
            m_ActivePointer = -1;
            var session = Ctx.Session;
            if (session != null && commit)
            {
                var sel = session.Viewport.Selection;
                switch (kind)
                {
                    case CurveDragKind.Keys:
                        if (m_Moved)
                        {
                            if (frames != 0 || display != 0f) KeyEditCommands.MoveSelectedWithValue(Ctx, frames, map.FromDisplay(display) - map.FromDisplay(0f));
                        }
                        else if (m_ClickedSelectedKey) sel.SetKeys(new List<KeyRef> { m_ClickedKey });
                        break;
                    case CurveDragKind.Marquee:
                        if (m_Moved) ApplyMarquee(sel);
                        else
                        {
                            if (!m_Additive && !m_Toggle) sel.ClearKeys();
                            session.Viewport.Time.SetFrame(m_Model.Scale.XToNearestFrame(p.x));
                        }
                        break;
                }
            }
            if (kind == CurveDragKind.Tangent) Ctx.RequestSample();
            m_BaseSelection = null;
            m_InteractionId = null;
            m_Repaint();
        }

        private void MoveKeys(Vector2 p, bool constrain)
        {
            var axis = m_Model.Axis;
            float dx = p.x - m_Down.x, dy = p.y - m_Down.y;
            if (constrain)
            {
                if (m_DragAxis == 0 && (Mathf.Abs(dx) > 6f || Mathf.Abs(dy) > 6f)) m_DragAxis = Mathf.Abs(dx) >= Mathf.Abs(dy) ? 1 : 2;
                if (m_DragAxis == 1) dy = 0f;
                else if (m_DragAxis == 2) dx = 0f;
            }
            else m_DragAxis = 0;
            int frames = Mathf.RoundToInt(dx / m_Model.Scale.PixelsPerFrame);
            // 先頭のキーが 0 フレームより前へ行かないようにする
            var session = Ctx.Session;
            if (session != null)
            {
                int minFrame = int.MaxValue;
                foreach (var k in session.Viewport.Selection.Keys) minFrame = Mathf.Min(minFrame, FrameMath.TimeToNearestFrame(k.Time, m_Model.Fps));
                if (minFrame != int.MaxValue) frames = Mathf.Max(frames, -minFrame);
            }
            m_Model.DragFrames = frames;
            m_Model.DragDisplayValue = -dy / axis.PixelsPerValue;
        }

        private void DragTangent(Vector2 p, bool weight)
        {
            var session = Ctx.Session;
            if (session == null) return;
            var h = m_Handle;
            var delta = p - h.KeyPosition;
            float slope = CurveViewMath.SlopeFromHandle(delta, h.IsOut, h.Track.Map, m_Model.Axis, m_Model.PixelsPerSecond);
            float? w = weight ? CurveViewMath.WeightFromHandle(delta, h.IsOut, m_SegmentWidth) : (float?)null;
            var keys = new List<KeyRef> { h.Key };
            var result = KeyOperations.SetTangents(Ctx.EditDocument, keys, h.IsOut ? (float?)null : slope, h.IsOut ? slope : (float?)null,
                m_InteractionId, h.IsOut ? null : w, h.IsOut ? w : null);
            Ctx.RunEdit(result);
            Ctx.RequestSample();
        }

        private void Pan(Vector2 p)
        {
            var d = p - m_PanLast;
            m_PanLast = p;
            m_Model.Scale.FirstFrame -= d.x / m_Model.Scale.PixelsPerFrame;
            var axis = m_Model.Axis;
            float dv = d.y / axis.PixelsPerValue;
            m_Model.SetRange(axis.Min + dv, axis.Max + dv);
        }

        private void ApplyMarquee(SelectionState sel)
        {
            var rect = m_Model.Marquee;
            var axis = m_Model.Axis;
            var inside = new List<KeyRef>();
            foreach (var t in m_Model.Tracks)
            {
                foreach (var k in t.Track.Curve.Keys)
                {
                    var pos = CurveViewMath.KeyPosition(m_Model.Scale, axis, t.Map, k, m_Model.Fps);
                    if (rect.Contains(pos)) inside.Add(new KeyRef(t.Id, k.Time));
                }
            }
            var result = new List<KeyRef>();
            if (m_Additive)
            {
                result.AddRange(m_BaseSelection);
                foreach (var k in inside) if (!result.Contains(k)) result.Add(k);
            }
            else if (m_Toggle)
            {
                foreach (var k in m_BaseSelection) if (!inside.Contains(k)) result.Add(k);
                foreach (var k in inside) if (!m_BaseSelection.Contains(k)) result.Add(k);
            }
            else result.AddRange(inside);
            sel.SetKeys(result);
        }

        /// <summary>表示中のカーブのキーで、p に最も近いもの（当たりの半径以内）。</summary>
        public bool TryHitKey(Vector2 p, out KeyRef key, out CurveTrackView track)
        {
            key = default;
            track = null;
            float best = CurveViewMath.KeyHitRadius;
            var axis = m_Model.Axis;
            foreach (var t in m_Model.Tracks)
            {
                foreach (var k in t.Track.Curve.Keys)
                {
                    var pos = CurveViewMath.KeyPosition(m_Model.Scale, axis, t.Map, k, m_Model.Fps);
                    if (pos.x < p.x - best || pos.x > p.x + best) continue;
                    float d = Vector2.Distance(pos, p);
                    if (d <= best)
                    {
                        best = d;
                        key = new KeyRef(t.Id, k.Time);
                        track = t;
                    }
                }
            }
            return track != null;
        }

        // ---------------- ホイール、キー ----------------

        public void OnWheel(WheelEvent e)
        {
            var p = (Vector2)e.localMousePosition;
            if (e.actionKey || e.ctrlKey)
            {
                m_Model.Scale.Zoom(e.delta.y > 0 ? 1f / 1.2f : 1.2f, p.x);
            }
            else if (e.shiftKey)
            {
                m_Model.Scale.FirstFrame += (e.delta.y > 0 ? 1f : -1f) * 40f / m_Model.Scale.PixelsPerFrame;
            }
            else
            {
                UpdateModel();
                var axis = m_Model.Axis;
                float min = axis.Min, max = axis.Max;
                CurveViewMath.ZoomRange(ref min, ref max, axis.YToValue(p.y), e.delta.y > 0 ? 1.15f : 1f / 1.15f);
                m_Model.SetRange(min, max);
            }
            m_Repaint();
            e.StopPropagation();
        }

        /// <summary>キー入力。扱ったら true。</summary>
        public bool OnKeyDown(KeyDownEvent e, Action<Vector2> showTangentMenu = null)
        {
            var session = Ctx.Session;
            if (session == null) return false;
            if (e.actionKey || e.ctrlKey || e.altKey) return false;
            switch (e.keyCode)
            {
                case KeyCode.Delete:
                case KeyCode.Backspace:
                    KeyEditCommands.DeleteSelected(Ctx);
                    return true;
                case KeyCode.F:
                    FitSelection();
                    return true;
                case KeyCode.Home:
                    FitAll();
                    return true;
                case KeyCode.T when e.shiftKey:
                    showTangentMenu?.Invoke(new Vector2(m_Plot.contentRect.width * 0.5f, m_Plot.contentRect.height * 0.5f));
                    return showTangentMenu != null;
                case KeyCode.LeftArrow:
                    TimelineCommands.StepFrame(Ctx, -1);
                    return true;
                case KeyCode.RightArrow:
                    TimelineCommands.StepFrame(Ctx, 1);
                    return true;
            }
            return false;
        }

        /// <summary>選んだキーに縦軸を合わせる（キーが無ければ全体）。</summary>
        public void FitSelection()
        {
            m_Model.FitMode = Ctx.Session != null && Ctx.Session.Viewport.Selection.Keys.Count > 0 ? CurveFitMode.Selection : CurveFitMode.Auto;
            m_Repaint();
        }

        /// <summary>表示中のカーブすべてに縦軸を合わせる（自動）。</summary>
        public void FitAll()
        {
            m_Model.FitMode = CurveFitMode.Auto;
            m_Repaint();
        }

        // ---------------- メニュー ----------------

        private static readonly (TangentMode mode, string key)[] s_Modes =
        {
            (TangentMode.ClampedAuto, "ui.curve.mode.clampedAuto"),
            (TangentMode.Auto, "ui.curve.mode.auto"),
            (TangentMode.Linear, "ui.curve.mode.linear"),
            (TangentMode.Constant, "ui.curve.mode.constant"),
            (TangentMode.Free, "ui.curve.mode.free"),
        };

        /// <summary>接線モードの項目（Shift+T のメニュー。左右、左だけ、右だけ）。</summary>
        public List<CurveMenuItem> BuildTangentMenu()
        {
            var items = new List<CurveMenuItem>();
            bool any = KeyEditCommands.SelectedCount(Ctx) > 0;
            foreach (var (mode, key) in s_Modes)
            {
                var m = mode;
                items.Add(new CurveMenuItem { Key = key, Label = UiText.Get(key), Enabled = any, Invoke = () => KeyEditCommands.SetTangentMode(Ctx, m) });
            }
            items.Add(new CurveMenuItem { Separator = true });
            items.Add(new CurveMenuItem { Key = "ui.curve.broken", Label = UiText.Get("ui.curve.broken"), Enabled = any, Invoke = () => KeyEditCommands.SetBroken(Ctx, true) });
            items.Add(new CurveMenuItem { Key = "ui.curve.unbroken", Label = UiText.Get("ui.curve.unbroken"), Enabled = any, Invoke = () => KeyEditCommands.SetBroken(Ctx, false) });
            items.Add(new CurveMenuItem { Separator = true });
            foreach (var (mode, key) in s_Modes)
            {
                var m = mode;
                items.Add(new CurveMenuItem
                {
                    Key = key + ".left", Label = UiText.Get("ui.curve.side.left") + "/" + UiText.Get(key), Enabled = any,
                    Invoke = () => KeyEditCommands.SetTangentMode(Ctx, m, TangentSide.Left),
                });
            }
            foreach (var (mode, key) in s_Modes)
            {
                var m = mode;
                items.Add(new CurveMenuItem
                {
                    Key = key + ".right", Label = UiText.Get("ui.curve.side.right") + "/" + UiText.Get(key), Enabled = any,
                    Invoke = () => KeyEditCommands.SetTangentMode(Ctx, m, TangentSide.Right),
                });
            }
            return items;
        }

        /// <summary>右クリックのメニューの項目。</summary>
        public List<CurveMenuItem> BuildMenu()
        {
            var items = new List<CurveMenuItem>();
            var session = Ctx.Session;
            if (session == null) return items;
            int n = KeyEditCommands.SelectedCount(Ctx);
            bool any = n > 0;
            var state = session.Viewport.CurveView;
            foreach (var it in BuildTangentMenu())
            {
                if (it.Separator) { items.Add(it); continue; }
                it.Label = UiText.Get("ui.curve.menu.tangent") + "/" + it.Label;
                items.Add(it);
            }
            items.Add(new CurveMenuItem { Separator = true });
            items.Add(new CurveMenuItem { Key = "ui.curve.fitSelection", Label = UiText.Get("ui.curve.fitSelection"), Invoke = FitSelection });
            items.Add(new CurveMenuItem { Key = "ui.curve.fitAll", Label = UiText.Get("ui.curve.fitAll"), Invoke = FitAll });
            items.Add(new CurveMenuItem
            {
                Key = "ui.curve.normalize", Label = UiText.Get("ui.curve.normalize"), Checked = state.Normalize,
                Invoke = () => { state.SetNormalize(!state.Normalize); m_Model.FitMode = CurveFitMode.Auto; },
            });
            items.Add(new CurveMenuItem { Separator = true });
            items.Add(new CurveMenuItem { Key = "ui.keys.copy", Label = UiText.Get("ui.keys.copy"), Enabled = any, Invoke = () => KeyEditCommands.CopySelected(Ctx) });
            items.Add(new CurveMenuItem
            {
                Key = "ui.keys.paste", Label = UiText.Get("ui.keys.paste"), Enabled = KeyOperations.Clipboard != null,
                Invoke = () => KeyEditCommands.PasteAtPlayhead(Ctx),
            });
            items.Add(new CurveMenuItem
            {
                Key = "ui.keys.duplicate", Label = UiText.Get("ui.keys.duplicate"), Enabled = any, Invoke = RequestDuplicate,
            });
            items.Add(new CurveMenuItem { Key = "ui.keys.delete", Label = UiText.Get("ui.keys.delete"), Enabled = any, Invoke = () => KeyEditCommands.DeleteSelected(Ctx) });
            items.Add(new CurveMenuItem { Separator = true });
            items.Add(new CurveMenuItem { Key = "ui.keys.snap", Label = UiText.Get("ui.keys.snap"), Enabled = any, Invoke = () => KeyEditCommands.SnapSelected(Ctx) });
            items.Add(new CurveMenuItem { Key = "ui.keys.reverse", Label = UiText.Get("ui.keys.reverse"), Enabled = n >= 2, Invoke = () => KeyEditCommands.ReverseSelected(Ctx) });
            items.Add(new CurveMenuItem { Key = "ui.keys.repeat", Label = UiText.Get("ui.keys.repeat"), Enabled = n >= 2, Invoke = RequestRepeat });
            return items;
        }

        /// <summary>複製のずらし量を尋ねてから複製する（Ctrl+D、メニュー）。</summary>
        public void RequestDuplicate()
        {
            if (KeyEditCommands.SelectedCount(Ctx) == 0) return;
            int def = KeyEditCommands.DefaultDuplicateOffset(Ctx);
            if (m_Prompt != null) m_Prompt.ShowInt(UiText.Get("ui.keys.duplicate.prompt"), def, 1, v => KeyEditCommands.DuplicateSelected(Ctx, v));
            else KeyEditCommands.DuplicateSelected(Ctx, def);
        }

        private void RequestRepeat()
        {
            if (m_Prompt != null) m_Prompt.ShowInt(UiText.Get("ui.keys.repeat.prompt"), 2, 1, v => KeyEditCommands.RepeatSelected(Ctx, v));
        }

        public void PopulateContextMenu(ContextualMenuPopulateEvent e)
        {
            if (Ctx.Session == null) return;
            foreach (var item in BuildMenu())
            {
                if (item.Separator) { e.menu.AppendSeparator(); continue; }
                var it = item;
                e.menu.AppendAction(it.Label, _ => it.Invoke(),
                    _ => !it.Enabled ? DropdownMenuAction.Status.Disabled : it.Checked ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
            }
            e.StopPropagation();
        }
    }
}
