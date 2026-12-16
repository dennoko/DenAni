using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Dennokoworks.DenAni.Editor.Features.OnionSkin
{
    /// <summary>
    /// セッションのプレビューで別のフレームをサンプリングして、アバターのメッシュをベイクする。<see cref="EndCapture"/> で現在フレームに戻す
    /// （SessionRuntime.SampleNow）。上書きバッファは残像に含めない。
    /// </summary>
    public sealed class PreviewOnionSkinSampler : IOnionSkinSampler, IOnionSkinSignatureSource
    {
        private readonly SessionRuntime m_Runtime;

        public PreviewOnionSkinSampler(SessionRuntime runtime)
        {
            m_Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        }

        public OnionSkinSnapshot Capture(int frame)
        {
            var session = m_Runtime.Session;
            var root = session?.Avatar?.Root;
            if (root == null) return null;
            if (m_Runtime.Preview == null) m_Runtime.SampleNow();
            var preview = m_Runtime.Preview;
            if (preview == null) return null;
            var compiled = session.Compiler.Compile(CompileMode.Preview);
            float time = FrameMath.FrameToTime(frame, session.Document.FrameRate);
            preview.Sample(compiled, null, time);
            var snap = Bake(root, frame);
            if (TryComputeSignature(compiled, time, out var sig)) snap.Signature = sig;
            return snap;
        }

        public bool TryGetSignature(int frame, out ulong signature)
        {
            signature = 0UL;
            var session = m_Runtime.Session;
            if (session == null) return false;
            var compiled = session.Compiler.Compile(CompileMode.Preview);
            return TryComputeSignature(compiled, FrameMath.FrameToTime(frame, session.Document.FrameRate), out signature);
        }

        /// <summary>
        /// 時刻 time の全チャンネルの値のハッシュ（FNV-1a、0 を避ける）。Passthrough（オブジェクト参照など）の
        /// カーブがあるときは、値で同一と言い切れないので false。
        /// </summary>
        public static bool TryComputeSignature(CompiledClip compiled, float time, out ulong signature)
        {
            signature = 0UL;
            if (compiled == null || compiled.ObjectReferenceTracks.Count > 0) return false;
            ulong h = 14695981039346656037UL;
            foreach (var ch in compiled.Channels)
            {
                var c = compiled.Curves[ch];
                if (c.IsPassthrough) return false;
                h = (h ^ (ulong)ch.GetHashCode()) * 1099511628211UL;
                h = (h ^ (uint)BitConverter.SingleToInt32Bits(c.Evaluate(time))) * 1099511628211UL;
            }
            signature = h == 0UL ? 1UL : h;
            return true;
        }

        public void EndCapture() => m_Runtime.SampleNow();

        /// <summary>root の下の表示中のメッシュを今の姿勢でベイクする。</summary>
        public static OnionSkinSnapshot Bake(GameObject root, int frame)
        {
            var snap = new OnionSkinSnapshot(frame);
            if (root == null) return snap;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (!smr.enabled || smr.sharedMesh == null) continue;
                var mesh = new Mesh { name = "DenAniOnionSkin", hideFlags = HideFlags.HideAndDontSave };
                smr.BakeMesh(mesh, true);
                var t = smr.transform;
                snap.Add(mesh, Matrix4x4.TRS(t.position, t.rotation, Vector3.one), true);
            }
            foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!mr.enabled) continue;
                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                snap.Add(mf.sharedMesh, mr.transform.localToWorldMatrix, false);
            }
            return snap;
        }
    }

    /// <summary>残像の描画（Graphics.DrawMesh。シェーダー Hidden/DenAni/OnionSkin）。</summary>
    public static class OnionSkinRenderer
    {
        public const string ShaderName = "Hidden/DenAni/OnionSkin";
        private static Material s_Material;
        private static MaterialPropertyBlock s_Block;
        private static readonly int s_ColorId = Shader.PropertyToID("_Color");

        /// <summary>描画用のマテリアル（シェーダーが見つからなければ null）。</summary>
        public static Material Material
        {
            get
            {
                if (s_Material != null) return s_Material;
                var shader = Shader.Find(ShaderName);
                if (shader == null) return null;
                s_Material = new Material(shader) { name = "DenAniOnionSkin", hideFlags = HideFlags.HideAndDontSave };
                return s_Material;
            }
        }

        /// <summary>スナップショットを色を付けて描く（camera が null なら全カメラ）。</summary>
        public static void Draw(OnionSkinSnapshot snapshot, Color color, Camera camera)
        {
            if (snapshot == null || snapshot.IsDisposed) return;
            var mat = Material;
            if (mat == null) return;
            if (s_Block == null) s_Block = new MaterialPropertyBlock();
            s_Block.SetColor(s_ColorId, color);
            foreach (var e in snapshot.Entries)
            {
                if (e.Mesh == null) continue;
                for (int sub = 0; sub < e.Mesh.subMeshCount; sub++)
                    Graphics.DrawMesh(e.Mesh, e.Matrix, mat, 0, camera, sub, s_Block, false, false, false);
            }
        }

        /// <summary>マテリアルを破棄する。</summary>
        public static void ReleaseResources()
        {
            if (s_Material != null) Object.DestroyImmediate(s_Material);
            s_Material = null;
        }
    }

    /// <summary>
    /// オニオンスキンの制御（P2-ONI-01）。UI（ツールバーのトグルと設定）は <see cref="Settings"/> を変えて <see cref="Attach"/> /
    /// <see cref="Detach"/> する。Attach 中は EditorApplication.update で残像を作り（時間の予算内）、SceneView に描く。
    /// 再生中と、セッションが有効でないときは何もしない。
    /// </summary>
    public sealed class OnionSkinController : IDisposable
    {
        private readonly SessionRuntime m_Runtime;
        private readonly OnionSkinCache m_Cache = new OnionSkinCache();
        private readonly OnionSkinUpdater m_Updater;
        private OnionSkinSettings m_Settings;
        private List<OnionSkinGhost> m_Plan = new List<OnionSkinGhost>();
        private bool m_Attached;

        public OnionSkinController(SessionRuntime runtime, OnionSkinSettings settings = null, IOnionSkinSampler sampler = null)
        {
            m_Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            m_Settings = settings?.Clone() ?? new OnionSkinSettings();
            m_Updater = new OnionSkinUpdater(m_Cache, sampler ?? new PreviewOnionSkinSampler(runtime));
        }

        public OnionSkinSettings Settings => m_Settings;
        public IReadOnlyList<OnionSkinGhost> CurrentPlan => m_Plan;
        public OnionSkinCache Cache => m_Cache;
        public bool IsComplete => m_Updater.IsComplete;

        /// <summary>設定を変える（キャッシュは世代が変わらない限り使い回す）。</summary>
        public void SetSettings(OnionSkinSettings settings)
        {
            m_Settings = settings?.Clone() ?? new OnionSkinSettings();
            if (!m_Settings.Enabled) m_Cache.Clear();
            SceneView.RepaintAll();
        }

        public void Attach()
        {
            if (m_Attached) return;
            m_Attached = true;
            EditorApplication.update += Tick;
            SceneView.duringSceneGui += OnSceneGui;
        }

        public void Detach()
        {
            if (!m_Attached) return;
            m_Attached = false;
            EditorApplication.update -= Tick;
            SceneView.duringSceneGui -= OnSceneGui;
            SceneView.RepaintAll();
        }

        /// <summary>今の計画を作り直して、足りない残像を作る。</summary>
        public void Tick()
        {
            var session = m_Runtime.Session;
            if (!m_Settings.Enabled || session == null || !m_Runtime.Lifecycle.IsActive || !m_Runtime.IsAvatarAlive)
            {
                m_Plan.Clear();
                return;
            }
            var time = session.Viewport.Time;
            if (time.IsPlaying || !time.PreviewEnabled) return;
            var doc = session.Document;
            m_Plan = OnionSkinPlanner.Plan(time.CurrentFrame, doc.LengthFrames, m_Settings,
                m_Settings.StepMode == OnionSkinStepMode.Keys ? CollectKeyFrames(doc) : null);
            int made = m_Updater.Update(m_Plan, doc.Revision, m_Settings.TimeBudgetMilliseconds);
            if (made > 0) SceneView.RepaintAll();
        }

        /// <summary>キャッシュにある残像を描く。</summary>
        public void Draw(Camera camera)
        {
            if (!m_Settings.Enabled) return;
            var time = m_Runtime.Session?.Viewport.Time;
            if (time == null || time.IsPlaying) return;
            foreach (var g in m_Plan)
                if (m_Cache.TryGet(g.Frame, out var snap)) OnionSkinRenderer.Draw(snap, g.Color, camera);
        }

        private void OnSceneGui(SceneView view)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            Draw(view.camera);
        }

        /// <summary>ドキュメントのキーのフレーム（昇順、重複なし）。</summary>
        public static List<int> CollectKeyFrames(Model.Document.IReadOnlyClipDocument doc)
        {
            var set = new SortedSet<int>();
            if (doc != null)
            {
                foreach (var t in doc.Tracks)
                    foreach (var k in t.Curve.Keys)
                        set.Add((int)Math.Round(FrameMath.TimeToFrame(k.Time, doc.FrameRate)));
            }
            return new List<int>(set);
        }

        public void Dispose()
        {
            Detach();
            m_Cache.Dispose();
        }
    }
}
