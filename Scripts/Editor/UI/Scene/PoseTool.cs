using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// 統合ポーズツール（UI_UX_PLAN.md §4.1。C-01、C-13）。Scene の標準ツールはこれ 1 つ（選択、FK、IK を内部部品として使う）。
    /// <list type="bullet">
    /// <item>ボーンの点をクリック → 選択して回転リング（Shift で追加選択）。点からそのままドラッグ → トラックボール回転</item>
    /// <item>手首・足首の IK エフェクタ（立方体）を押してそのままドラッグ → カメラに平行な平面上で IK 移動。クリックで選ぶと、そのボーンの回転リングと軸付きの移動ハンドルを出す</item>
    /// <item>肘・膝のポール、注視点、腰の IK: Alt を押している間か「詳細ハンドル」（<see cref="DenAniUserPrefs.ShowIkDetails"/>）のときだけ表示</item>
    /// <item>ダブルクリック → 部位ごと選ぶ。右クリック → メニュー（リセット、反転コピー、部位を選択、キーの削除、コピー、貼り付け）</item>
    /// <item>ホバー: ボーン名と状態。Ctrl+C / Ctrl+V: ボーンを選んでいるときだけポーズのコピーと貼り付け（それ以外は Unity に任せる）</item>
    /// </list>
    /// ドラッグはすべて <see cref="SceneDragState"/> に登録する（Esc のショートカットで取り消せる）。評価は <see cref="ToolContext.CreateSampler"/>（作業モードに従う）。
    /// </summary>
    [DenAniExtension(ToolId, Order = 0)]
    public sealed partial class PoseTool : ISceneTool
    {
        public const string ToolId = "denani.tool.pose";

        /// <summary>ボーンの点の当たりの半径（ピクセル）。</summary>
        public const float BonePickRadius = 9f;
        /// <summary>IK エフェクタの当たりの半径（ピクセル）。</summary>
        public const float EffectorPickRadius = 12f;
        /// <summary>ポールと注視点の当たりの半径（ピクセル）。</summary>
        public const float DetailPickRadius = 10f;
        /// <summary>腰の IK の輪の当たりの幅（ピクセル。輪の線から内外にこの幅）。</summary>
        public const float HipsRingPickWidth = 5f;

        private static readonly int s_Hash = "DenAni.PoseTool".GetHashCode();

        private readonly FkTool m_Fk = new FkTool();
        private readonly IkTool m_Ik = new IkTool();
        private readonly List<PickCandidate> m_Candidates = new List<PickCandidate>();

        private int m_ControlId;
        private bool m_Pressed;
        private bool m_Dragging;
        private bool m_WasSelectedOnPress;
        private PickCandidate m_Target;
        private Vector2 m_DownMouse;
        private Ray m_DownRay;
        private Vector3 m_DownTargetPosition;
        private Vector3 m_CameraForward;
        private Vector3 m_CameraRight;
        private Vector3 m_CameraUp;
        private Quaternion m_Trackball = Quaternion.identity;
        private PickCandidate? m_Hover;
        private bool m_LastAlt;
        private GUIStyle m_LabelStyle;

        public PoseTool()
        {
            SceneUiText.EnsureRegistered();
        }

        public string Id => ToolId;
        public string TitleKey => "ui.scene.tool.pose";
        public int Order => 0;

        /// <summary>内部の FK 部品（テスト用）。</summary>
        public FkTool Fk => m_Fk;
        /// <summary>内部の IK 部品（テスト用）。</summary>
        public IkTool Ik => m_Ik;

        public void OnActivate(ToolContext context)
        {
            ResetPress();
            m_Hover = null;
            m_Fk.OnActivate(context);
            m_Ik.OnActivate(context);
        }

        public void OnDeactivate()
        {
            if (m_Pressed && GUIUtility.hotControl == m_ControlId && m_ControlId != 0) GUIUtility.hotControl = 0;
            ResetPress();
            m_Hover = null;
            m_Fk.OnDeactivate();
            m_Ik.OnDeactivate();
        }

        public void OnSceneGUI(ToolContext context)
        {
            var e = Event.current;
            if (e == null) return;
            var session = context.Session;
            if (HandleCommand(context, e)) return;

            var humanoid = context.Humanoid;
            bool hasIk = humanoid != null && humanoid.Rig != null;
            if (hasIk && e.type == EventType.Layout && !m_Ik.IsDragging) m_Ik.UpdateHandlePoses(context);
            bool showDetails = DenAniUserPrefs.ShowIkDetails || e.alt;
            if (e.alt != m_LastAlt)
            {
                m_LastAlt = e.alt;
                context.Repaint();
            }

            m_ControlId = GUIUtility.GetControlID(s_Hash, FocusType.Passive);
            var type = e.GetTypeForControl(m_ControlId);

            // Esc のショートカットなどで外から取り消された
            if (m_Pressed && type != EventType.Layout && type != EventType.Repaint && GUIUtility.hotControl != m_ControlId) ResetPress();

            var bones = SceneBones.Get(session.Avatar);
            switch (type)
            {
                case EventType.MouseMove:
                {
                    BuildCandidates(context, bones, hasIk, showDetails);
                    int hit = PoseToolMath.Pick(m_Candidates, e.mousePosition);
                    PickCandidate? hover = hit >= 0 ? m_Candidates[hit] : (PickCandidate?)null;
                    if (!SameTarget(hover, m_Hover))
                    {
                        m_Hover = hover;
                        context.Repaint();
                    }
                    break;
                }
                case EventType.MouseDown:
                {
                    if (e.button != 0 || GUIUtility.hotControl != 0) break;
                    BuildCandidates(context, bones, hasIk, showDetails);
                    int hit = PoseToolMath.Pick(m_Candidates, e.mousePosition);
                    if (hit < 0) break;
                    var c = m_Candidates[hit];
                    // Ctrl を押しながら手首・足首の立方体を掴むと、そのボーンのトラックボールになる（IM7。ボーンの点が立方体と重なるため）
                    if (c.Kind == PickKind.IkEffector && e.control && IkTool.EffectorBone((IkHandle)c.Id) is HumanBodyBones wrist &&
                        PoseToolMath.TryRetargetToWristTrackball(c, true, IndexOfHumanBone(bones, (int)wrist), out var wristCandidate))
                        c = wristCandidate;
                    // Alt + 左ドラッグは Unity のカメラの回転。詳細のハンドル以外は譲る
                    if (e.alt && c.Kind != PickKind.IkDetail) break;
                    if (e.clickCount == 2 && c.Kind == PickKind.Bone)
                    {
                        var bone = BoneAt(bones, c.Id);
                        if (bone != null && PoseToolActions.TryGetPart(bone.HumanBone, out var part))
                        {
                            PoseToolActions.SelectPart(session, bones, part, bone.HumanBone);
                            IkToolState.Selected = null;
                        }
                        e.Use();
                        context.Repaint();
                        break;
                    }
                    m_Pressed = true;
                    m_Dragging = false;
                    m_Target = c;
                    m_DownMouse = e.mousePosition;
                    m_DownRay = HandleUtility.GUIPointToWorldRay(e.mousePosition);
                    GUIUtility.hotControl = m_ControlId;
                    SelectOnPress(context, bones, c, e.shift);
                    e.Use();
                    context.Repaint();
                    break;
                }
                case EventType.MouseDrag:
                {
                    if (!m_Pressed || GUIUtility.hotControl != m_ControlId) break;
                    if (!m_Dragging && PoseToolMath.IsDrag(m_DownMouse, e.mousePosition)) StartDrag(context, bones, e.mousePosition);
                    if (m_Dragging) UpdateDrag(context, e);
                    e.Use();
                    break;
                }
                case EventType.MouseUp:
                {
                    if (!m_Pressed || GUIUtility.hotControl != m_ControlId || e.button != 0) break;
                    GUIUtility.hotControl = 0;
                    if (m_Dragging) CompleteDrag(context);
                    else ClickRelease(context, bones, e.shift);
                    ResetPress();
                    e.Use();
                    context.Repaint();
                    break;
                }
                case EventType.KeyDown:
                {
                    if (e.keyCode == KeyCode.LeftAlt || e.keyCode == KeyCode.RightAlt) context.Repaint();
                    if (e.keyCode == KeyCode.Escape && (m_Pressed || SceneDragState.IsDragging))
                    {
                        // ショートカットに取られなかった Esc（ショートカットと同じ順: ドラッグの取り消し）
                        SceneDragState.CancelActive();
                        if (GUIUtility.hotControl == m_ControlId) GUIUtility.hotControl = 0;
                        ResetPress();
                        context.RequestSample();
                        e.Use();
                    }
                    break;
                }
                case EventType.KeyUp:
                    if (e.keyCode == KeyCode.LeftAlt || e.keyCode == KeyCode.RightAlt) context.Repaint();
                    break;
                case EventType.MouseLeaveWindow:
                    if (m_Hover.HasValue)
                    {
                        m_Hover = null;
                        context.Repaint();
                    }
                    break;
                case EventType.ContextClick:
                {
                    BuildCandidates(context, bones, hasIk, showDetails);
                    int hit = PoseToolMath.Pick(m_Candidates, e.mousePosition);
                    if (hit < 0) break;
                    var bone = BoneOfCandidate(bones, m_Candidates[hit]) ?? DetailBone(bones, m_Candidates[hit]);
                    if (bone == null) break;
                    if (!SceneBones.IsSelected(session.Viewport.Selection, bone)) SceneBones.Select(session, bone);
                    IkHandle? effector = m_Candidates[hit].Kind == PickKind.IkEffector ? (IkHandle)m_Candidates[hit].Id : (IkHandle?)null;
                    ShowContextMenu(context, bones, bone, effector);
                    e.Use();
                    break;
                }
            }

            // ---- 描画とハンドル ----
            SceneBones.DrawPoints(context, m_Hover.HasValue ? BoneOfCandidate(bones, m_Hover.Value) : null);
            if (hasIk)
            {
                IkHandle? hoverHandle = m_Hover.HasValue && m_Hover.Value.Kind != PickKind.Bone ? (IkHandle)m_Hover.Value.Id : (IkHandle?)null;
                m_Ik.DrawMarkers(context, showDetails, hoverHandle);
            }
            if (!m_Ik.IsDragging) m_Fk.DrawHandles(context, FkHandleBone(session, hasIk));
            if (hasIk && !m_Fk.IsDragging) m_Ik.DrawSelectedHandle(context);
            if (e.type == EventType.Repaint && m_Hover.HasValue && !m_Pressed && GUIUtility.hotControl == 0) DrawHoverLabel(context, bones, m_Hover.Value);
        }

        // ---------------- 当たり判定 ----------------

        private void BuildCandidates(ToolContext context, IReadOnlyList<SceneBone> bones, bool hasIk, bool showDetails)
        {
            m_Candidates.Clear();
            var cam = Camera.current != null ? Camera.current : context.SceneView != null ? context.SceneView.camera : null;
            if (cam == null) return;
            var camT = cam.transform;
            for (int i = 0; i < bones.Count; i++)
            {
                var t = bones[i].Transform;
                if (t == null) continue;
                var pos = t.position;
                m_Candidates.Add(new PickCandidate(PickKind.Bone, i, HandleUtility.WorldToGUIPoint(pos), BonePickRadius, Depth(camT, pos)));
            }
            if (!hasIk) return;
            foreach (var h in IkTool.AllHandles)
            {
                if (!m_Ik.TryGetHandle(h, out var pos, out _)) continue;
                bool effector = IkTool.IsEffector(h);
                if (!effector && !showDetails && IkToolState.Selected != h) continue;
                var screen = HandleUtility.WorldToGUIPoint(pos);
                float depth = Depth(camT, pos);
                if (h == IkHandle.Hips)
                {
                    float ring = HandleUtility.GetHandleSize(pos) * IkTool.HipsRingRadius;
                    float px = Vector2.Distance(screen, HandleUtility.WorldToGUIPoint(pos + camT.right * ring));
                    m_Candidates.Add(new PickCandidate(PickKind.IkDetail, (int)h, screen, px + HipsRingPickWidth, depth, Mathf.Max(0f, px - HipsRingPickWidth)));
                    continue;
                }
                m_Candidates.Add(new PickCandidate(effector ? PickKind.IkEffector : PickKind.IkDetail, (int)h, screen,
                    effector ? EffectorPickRadius : DetailPickRadius, depth));
            }
        }

        /// <summary>
        /// FK の回転リングを出すボーン。手首・足首の IK エフェクタを選んでいるときは、IK の回転ギズモ（ねじれを前腕・下腿へ分配する）が
        /// 同じ場所に出るので、FK のリングは出さない（Ctrl + ドラッグのトラックボールか、ボーンの選択で FK の回転になる）。
        /// </summary>
        private static SceneBone FkHandleBone(EditSession session, bool hasIk)
        {
            var selected = SceneBones.GetSelected(session);
            if (selected == null || !hasIk || !IkToolState.Settings.UseRotation) return selected;
            if (IkToolState.Selected is IkHandle h && IkTool.EffectorBone(h) is HumanBodyBones wrist && selected.HumanBone == (int)wrist) return null;
            return selected;
        }

        private static int IndexOfHumanBone(IReadOnlyList<SceneBone> bones, int humanBone)
        {
            for (int i = 0; i < bones.Count; i++) if (bones[i].HumanBone == humanBone) return i;
            return -1;
        }

        private static float Depth(Transform camera, Vector3 position) => camera.InverseTransformPoint(position).z;

        private static bool SameTarget(PickCandidate? a, PickCandidate? b)
        {
            if (a.HasValue != b.HasValue) return false;
            return !a.HasValue || (a.Value.Kind == b.Value.Kind && a.Value.Id == b.Value.Id);
        }

        private static SceneBone BoneAt(IReadOnlyList<SceneBone> bones, int index) => index >= 0 && index < bones.Count ? bones[index] : null;

        /// <summary>候補のボーン（エフェクタは手首・足首のボーン。詳細のハンドルは null）。</summary>
        private static SceneBone BoneOfCandidate(IReadOnlyList<SceneBone> bones, PickCandidate c)
        {
            if (c.Kind == PickKind.Bone) return BoneAt(bones, c.Id);
            if (c.Kind == PickKind.IkEffector && IkTool.EffectorBone((IkHandle)c.Id) is HumanBodyBones hb) return FindHumanBone(bones, (int)hb);
            return null;
        }

        private static SceneBone FindHumanBone(IReadOnlyList<SceneBone> bones, int humanBone)
        {
            foreach (var b in bones) if (b.HumanBone == humanBone) return b;
            return null;
        }

        // 右クリックで使う、詳細のハンドル（肘・膝のポール、腰の輪）のボーン
        private static SceneBone DetailBone(IReadOnlyList<SceneBone> bones, PickCandidate c)
        {
            if (c.Kind != PickKind.IkDetail) return null;
            var handle = (IkHandle)c.Id;
            if (handle == IkHandle.Hips) return FindHumanBone(bones, (int)HumanBodyBones.Hips);
            return IkTool.IsPole(handle) ? FindHumanBone(bones, (int)Limbs.Mid(IkDragOperation.LimbOf(handle))) : null;
        }

        // ---------------- 押す・ドラッグ・離す ----------------

        private void SelectOnPress(ToolContext context, IReadOnlyList<SceneBone> bones, PickCandidate c, bool shift)
        {
            var session = context.Session;
            var sel = session.Viewport.Selection;
            switch (c.Kind)
            {
                case PickKind.Bone:
                {
                    var bone = BoneAt(bones, c.Id);
                    if (bone == null) return;
                    m_WasSelectedOnPress = SceneBones.IsSelected(sel, bone);
                    if (!m_WasSelectedOnPress || shift) SceneBones.Select(session, bone, shift);
                    if (!shift) IkToolState.Selected = null;
                    break;
                }
                case PickKind.IkEffector:
                {
                    var bone = BoneOfCandidate(bones, c);
                    m_WasSelectedOnPress = bone != null && SceneBones.IsSelected(sel, bone);
                    if (bone != null && (!m_WasSelectedOnPress || shift)) SceneBones.Select(session, bone, shift);
                    IkToolState.Selected = (IkHandle)c.Id;
                    break;
                }
                default:
                    IkToolState.Selected = (IkHandle)c.Id;
                    break;
            }
        }

        private void ClickRelease(ToolContext context, IReadOnlyList<SceneBone> bones, bool shift)
        {
            // 複数選択の中のボーンをクリックしたら、そのボーンだけにする（ドラッグなら選択を保つ）
            if (shift || !m_WasSelectedOnPress) return;
            var bone = BoneOfCandidate(bones, m_Target);
            if (bone != null) SceneBones.Select(context.Session, bone);
        }

        private void StartDrag(ToolContext context, IReadOnlyList<SceneBone> bones, Vector2 mouse)
        {
            var cam = Camera.current != null ? Camera.current : context.SceneView != null ? context.SceneView.camera : null;
            if (cam == null) return;
            m_CameraForward = cam.transform.forward;
            m_CameraRight = cam.transform.right;
            m_CameraUp = cam.transform.up;
            if (m_Target.Kind == PickKind.Bone)
            {
                var bone = BoneAt(bones, m_Target.Id);
                if (bone == null) return;
                m_Fk.BeginTrackball(context, bone);
                if (!m_Fk.IsDragging) return;
                // 閾値までの移動も回転に含める
                m_Trackball = PoseToolMath.TrackballDelta(mouse - m_DownMouse, m_CameraRight, m_CameraUp);
                m_Fk.UpdateTrackball(context, m_Trackball);
                m_Dragging = true;
                return;
            }
            var handle = (IkHandle)m_Target.Id;
            if (!m_Ik.TryGetHandle(handle, out var pos, out _)) return;
            if (!m_Ik.BeginDrag(context, handle, freeDrag: true)) return;
            m_DownTargetPosition = pos;
            m_Dragging = true;
        }

        private void UpdateDrag(ToolContext context, Event e)
        {
            if (m_Target.Kind == PickKind.Bone)
            {
                if (!m_Fk.IsDragging) return;
                m_Trackball = PoseToolMath.AccumulateTrackball(m_Trackball, e.delta, m_CameraRight, m_CameraUp);
                m_Fk.UpdateTrackball(context, m_Trackball);
                return;
            }
            if (!m_Ik.IsDragging) return;
            var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            if (PoseToolMath.DragOnCameraPlane(m_DownTargetPosition, m_CameraForward, m_DownRay.origin, m_DownRay.direction, ray.origin, ray.direction, out var target))
                m_Ik.UpdateDrag(context, target);
        }

        private void CompleteDrag(ToolContext context)
        {
            if (m_Target.Kind == PickKind.Bone) m_Fk.Complete(context);
            else m_Ik.CompleteDrag(context);
        }

        private void ResetPress()
        {
            m_Pressed = false;
            m_Dragging = false;
            m_WasSelectedOnPress = false;
            m_Trackball = Quaternion.identity;
        }
    }
}
