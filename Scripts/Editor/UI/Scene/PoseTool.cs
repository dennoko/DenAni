using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Humanoid;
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
    public sealed class PoseTool : ISceneTool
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
                    var bone = BoneOfCandidate(bones, m_Candidates[hit]);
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

        // ---------------- Ctrl+C / Ctrl+V ----------------

        /// <summary>
        /// Scene ビューの Copy / Paste のコマンドを、ボーンを選んでいるときだけ横取りする（ポーズのコピーと貼り付け）。
        /// ボーンを選んでいなければ何もしない（Event を Use しないので、Unity の複製などに渡る）。横取りしたら true。
        /// </summary>
        private static bool HandleCommand(ToolContext context, Event e)
        {
            if (e.type != EventType.ValidateCommand && e.type != EventType.ExecuteCommand) return false;
            string name = e.commandName;
            if (name != "Copy" && name != "Paste") return false;
            var session = context.Session;
            if (!PoseToolActions.HasBoneSelection(session)) return false;
            if (e.type == EventType.ExecuteCommand)
            {
                if (name == "Copy") CopyPose(context);
                else PastePose(context);
            }
            e.Use();
            return true;
        }

        private static void CopyPose(ToolContext context)
        {
            int n = PoseToolActions.CopyPose(context.Session);
            Notify(context, n > 0 ? "ui.scene.notice.poseCopied" : "ui.scene.notice.nothingToCopy", n);
        }

        private static void PastePose(ToolContext context)
        {
            var result = PoseToolActions.PastePose(context.Session, context.AutoKey);
            EditActions.Report(context.Runtime, result);
            context.RequestSample();
            SceneView.RepaintAll();
        }

        private static void Notify(ToolContext context, string key, params object[] args)
        {
            var issue = new ValidationIssue(ValidationSeverity.Info, key, key, args);
            if (context.Runtime != null) context.Runtime.Notify(issue);
            else Debug.Log("[DenAni] " + issue.Message);
        }

        // ---------------- 右クリックのメニュー ----------------

        private void ShowContextMenu(ToolContext context, IReadOnlyList<SceneBone> bones, SceneBone bone, IkHandle? effector = null)
        {
            var session = context.Session;
            var menu = new GenericMenu();
            string name = BoneDisplayName(bone);

            // IK エフェクタ（手首・足首の立方体）の右クリック: ハンドルの空間とねじれの分配（IM7、P1-IK-07）
            if (effector.HasValue)
            {
                AddIkSpaceItems(menu, context, effector.Value);
                menu.AddSeparator(string.Empty);
            }

            menu.AddItem(new GUIContent(SceneUiText.Get("ui.scene.menu.reset")), false, () =>
            {
                if (PoseToolActions.ResetBone(session, bone.HumanBone, bone.Path) > 0)
                    Notify(context, "ui.scene.notice.boneReset", name);
                AfterMenu(context);
            });

            if (PoseToolActions.TryGetMirrorParts(bone.HumanBone, out var source, out var target))
            {
                menu.AddItem(new GUIContent(SceneUiText.Format("ui.scene.menu.mirror", PartName(source), PartName(target))), false, () =>
                {
                    EditActions.Report(context.Runtime, PoseToolActions.MirrorToOtherSide(session, source, context.AutoKey));
                    AfterMenu(context);
                });
            }
            else menu.AddDisabledItem(new GUIContent(SceneUiText.Get("ui.scene.menu.mirrorUnavailable")));

            if (PoseToolActions.TryGetPart(bone.HumanBone, out var part))
            {
                menu.AddItem(new GUIContent(SceneUiText.Format("ui.scene.menu.selectPart", PartName(part))), false, () =>
                {
                    PoseToolActions.SelectPart(session, SceneBones.Get(session.Avatar), part, bone.HumanBone);
                    IkToolState.Selected = null;
                    AfterMenu(context);
                });
            }
            else menu.AddDisabledItem(new GUIContent(SceneUiText.Get("ui.scene.menu.selectPartUnavailable")));

            var channels = PoseToolActions.ChannelsOfBone(session.Document, bone.HumanBone, bone.Path);
            int frame = session.Viewport.Time.CurrentFrame;
            var deleteContent = new GUIContent(SceneUiText.Get("ui.scene.menu.deleteKey"));
            if (PoseToolActions.CollectKeysAtFrame(session.Document, channels, frame).Count > 0)
            {
                menu.AddItem(deleteContent, false, () =>
                {
                    var result = PoseToolActions.BuildDeleteKeysAtFrame(session.Document, channels, frame);
                    context.Run(result);
                    EditActions.Report(context.Runtime, result);
                    AfterMenu(context);
                });
            }
            else menu.AddDisabledItem(deleteContent);

            // 接地（Humanoid だけ）
            if (PoseChannelSets.IsHumanoid(session))
            {
                menu.AddSeparator(string.Empty);
                if (GroundingOperation.TryGetFootOfBone(bone.HumanBone, out var foot))
                {
                    menu.AddItem(new GUIContent(SceneUiText.Get(foot == GroundFoot.Left ? "ui.scene.menu.plantLeft" : "ui.scene.menu.plantRight")), false, () =>
                    {
                        EditActions.PlantFoot(session, context.Runtime, foot);
                        AfterMenu(context);
                    });
                }
                menu.AddItem(new GUIContent(SceneUiText.Get("ui.scene.menu.groundBody")), false, () =>
                {
                    EditActions.GroundBody(session, context.Runtime);
                    AfterMenu(context);
                });
            }

            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent(SceneUiText.Get("ui.scene.menu.copyPose")), false, () => CopyPose(context));
            var pasteContent = new GUIContent(SceneUiText.Get("ui.scene.menu.pastePose"));
            if (PoseClipboard.HasPose) menu.AddItem(pasteContent, false, () => PastePose(context));
            else menu.AddDisabledItem(pasteContent);
            menu.ShowAsContext();
        }

        private static void AddIkSpaceItems(GenericMenu menu, ToolContext context, IkHandle handle)
        {
            string root = SceneUiText.Get("ui.scene.menu.ikSpace") + "/";
            var current = IkToolState.GetSpace(handle);
            var reference = IkToolState.GetReferenceObject(handle);
            void Set(IkHandleSpace? space, Transform obj)
            {
                IkToolState.SetSpace(handle, space, obj);
                AfterMenu(context);
            }

            menu.AddItem(new GUIContent(root + SceneUiText.Get("ui.scene.menu.ikSpace.follow")), !current.HasValue, () => Set(null, null));
            menu.AddItem(new GUIContent(root + SceneUiText.Get("ui.scene.menu.ikSpace.local")), current == IkHandleSpace.Local, () => Set(IkHandleSpace.Local, null));
            menu.AddItem(new GUIContent(root + SceneUiText.Get("ui.scene.menu.ikSpace.world")), current == IkHandleSpace.World, () => Set(IkHandleSpace.World, null));
            var selected = Selection.activeTransform;
            if (selected != null)
            {
                string objName = SceneUiText.Format("ui.scene.menu.ikSpace.object", selected.name);
                menu.AddItem(new GUIContent(root + objName), current == IkHandleSpace.Object && reference == selected, () => Set(IkHandleSpace.Object, selected));
            }
            else
            {
                string objName = reference != null
                    ? SceneUiText.Format("ui.scene.menu.ikSpace.object", reference.name)
                    : SceneUiText.Get("ui.scene.menu.ikSpace.objectNone");
                menu.AddDisabledItem(new GUIContent(root + objName), current == IkHandleSpace.Object);
            }
            menu.AddItem(new GUIContent(SceneUiText.Get("ui.scene.menu.distributeTwist")), IkToolState.Settings.DistributeTwist, () =>
            {
                IkToolState.Settings.DistributeTwist = !IkToolState.Settings.DistributeTwist;
                AfterMenu(context);
            });
        }

        private static void AfterMenu(ToolContext context)
        {
            context.RequestSample();
            SceneView.RepaintAll();
        }

        // ---------------- 表示名とホバー ----------------

        /// <summary>部位の表示名。</summary>
        public static string PartName(HumanPart part) => SceneUiText.Get("ui.scene.part." + part);

        /// <summary>ボーンの表示名（Humanoid は HumanBodyBones の名前、Generic は Transform の名前）。</summary>
        public static string BoneDisplayName(SceneBone bone)
        {
            if (bone == null) return string.Empty;
            if (bone.HumanBone >= 0 && bone.HumanBone < (int)HumanBodyBones.LastBone)
            {
                var hb = (HumanBodyBones)bone.HumanBone;
                // ローカライズしたボーン名（R2b の UiText）。無ければ英語の名前
                string localized = UiText.GetBoneName(hb);
                return string.IsNullOrEmpty(localized) || localized.StartsWith("ui.bone.", System.StringComparison.Ordinal)
                    ? ObjectNames.NicifyVariableName(hb.ToString())
                    : localized;
            }
            return bone.Transform != null ? bone.Transform.name : bone.Path;
        }

        /// <summary>ボーンの状態の文字（未登録の変更 / キーあり / キーなし、ロック中）。</summary>
        public static string StateText(BoneStatus state)
        {
            string s;
            if ((state & BoneStatus.Pending) != 0) s = SceneUiText.Get("ui.scene.state.pending");
            else if ((state & BoneStatus.KeyedAtCurrentFrame) != 0) s = SceneUiText.Get("ui.scene.state.keyed");
            else s = SceneUiText.Get("ui.scene.state.none");
            if ((state & BoneStatus.Locked) != 0) s += " · " + SceneUiText.Get("ui.scene.state.locked");
            return s;
        }

        private void DrawHoverLabel(ToolContext context, IReadOnlyList<SceneBone> bones, PickCandidate hover)
        {
            string text;
            var query = BoneStateQuery.For(context.Session);
            if (hover.Kind == PickKind.Bone)
            {
                var bone = BoneAt(bones, hover.Id);
                if (bone == null) return;
                text = BoneDisplayName(bone) + "  " + StateText(SceneBones.GetState(query, bone));
            }
            else
            {
                var handle = (IkHandle)hover.Id;
                text = SceneUiText.Format("ui.scene.hover.ik", SceneUiText.Get("ui.scene.ik." + handle));
                var bone = BoneOfCandidate(bones, hover);
                if (bone != null) text += "  " + StateText(SceneBones.GetState(query, bone));
            }
            if (m_LabelStyle == null)
            {
                m_LabelStyle = new GUIStyle(EditorStyles.miniLabel)
                {
                    normal = { textColor = Color.white },
                    padding = new RectOffset(4, 4, 1, 1),
                };
            }
            var content = new GUIContent(text);
            var size = m_LabelStyle.CalcSize(content);
            var rect = new Rect(hover.Screen.x + 12f, hover.Screen.y - size.y - 6f, size.x, size.y);
            Handles.BeginGUI();
            EditorGUI.DrawRect(rect, new Color(0f, 0f, 0f, 0.72f));
            GUI.Label(rect, content, m_LabelStyle);
            Handles.EndGUI();
        }
    }
}
