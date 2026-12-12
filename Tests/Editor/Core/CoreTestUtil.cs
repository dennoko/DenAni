using System;
using System.Collections.Generic;
using System.IO;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Core
{
    /// <summary>
    /// テスト用の Generic のアバター（Animator は Avatar なし）。TestAvatarFactory（WP2）に依存しないよう、ここで手で組み立てる。
    /// <code>
    /// DenAniTestAvatar (Animator)
    ///   Armature/Hips/Spine
    ///   Prop        (localPosition = PropInitialPosition)
    ///   Body        (SkinnedMeshRenderer、BlendShape "Smile" = SmileInitial)
    ///   Accessory   (有効)
    /// </code>
    /// </summary>
    public sealed class GenericAvatar
    {
        public const string HipsPath = "Armature/Hips";
        public const string SpinePath = "Armature/Hips/Spine";
        public const string PropPath = "Prop";
        public const string BodyPath = "Body";
        public const string AccessoryPath = "Accessory";
        public const string SmileName = "Smile";
        public const float SmileInitial = 10f;
        public static readonly Vector3 PropInitialPosition = new Vector3(0.25f, 0.5f, 0.75f);
        public static readonly Quaternion HipsInitialRotation = Quaternion.Euler(10f, 20f, 30f);

        public GameObject Root;
        public Animator Animator;
        public Transform Hips;
        public Transform Spine;
        public Transform Prop;
        public SkinnedMeshRenderer Body;
        public GameObject Accessory;
        public Mesh Mesh;
    }

    /// <summary>
    /// Core のテストの基底。生成した UnityEngine.Object、一時フォルダ（Assets/__DenAniTestTemp と OS の一時フォルダ）を
    /// [TearDown] で片付ける。
    /// </summary>
    public abstract class CoreTestBase
    {
        public const string TempAssetFolder = "Assets/__DenAniTestTemp";

        private readonly List<UnityEngine.Object> m_Objects = new List<UnityEngine.Object>();
        private string m_TempDir;
        private bool m_UsedAssetFolder;

        /// <summary>TearDown で破棄するオブジェクトとして登録する（アセットは破棄しない）。</summary>
        protected T Track<T>(T obj) where T : UnityEngine.Object
        {
            if (obj != null) m_Objects.Add(obj);
            return obj;
        }

        /// <summary>OS の一時フォルダ（テストごとに新しい。バックアップとジャーナルの保存先）。</summary>
        protected string TempDir
        {
            get
            {
                if (m_TempDir == null)
                {
                    m_TempDir = Path.Combine(Path.GetTempPath(), "DenAniTests_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(m_TempDir);
                }
                return m_TempDir;
            }
        }

        [TearDown]
        public void CoreTestBaseTearDown()
        {
            for (int i = m_Objects.Count - 1; i >= 0; i--)
            {
                var o = m_Objects[i];
                if (o != null && !EditorUtility.IsPersistent(o)) UnityEngine.Object.DestroyImmediate(o);
            }
            m_Objects.Clear();
            if (m_UsedAssetFolder && AssetDatabase.IsValidFolder(TempAssetFolder)) AssetDatabase.DeleteAsset(TempAssetFolder);
            m_UsedAssetFolder = false;
            if (m_TempDir != null)
            {
                try { Directory.Delete(m_TempDir, true); }
                catch (Exception e) { Debug.LogWarning("[DenAni tests] Failed to delete " + m_TempDir + ": " + e.Message); }
                m_TempDir = null;
            }
        }

        /// <summary>Assets/__DenAniTestTemp を作る（TearDown で消す）。</summary>
        protected string EnsureTempAssetFolder()
        {
            m_UsedAssetFolder = true;
            if (!AssetDatabase.IsValidFolder(TempAssetFolder)) AssetDatabase.CreateFolder("Assets", "__DenAniTestTemp");
            return TempAssetFolder;
        }

        /// <summary>一時フォルダにクリップのアセットを作る。fill でカーブなどを書く。</summary>
        protected AnimationClip CreateClipAsset(string name, Action<AnimationClip> fill = null, float frameRate = 60f)
        {
            var folder = EnsureTempAssetFolder();
            var clip = new AnimationClip { name = name, frameRate = frameRate };
            fill?.Invoke(clip);
            var path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + name + ".anim");
            AssetDatabase.CreateAsset(clip, path);
            AssetDatabase.SaveAssetIfDirty(clip);
            return clip;
        }

        /// <summary>メモリ上のクリップ（TearDown で破棄）。</summary>
        protected AnimationClip CreateClip(string name = "TestClip", float frameRate = 60f) =>
            Track(new AnimationClip { name = name, frameRate = frameRate });

        /// <summary>Generic のアバターを作る（TearDown で破棄）。</summary>
        protected GenericAvatar CreateGenericAvatar(string name = "DenAniTestAvatar")
        {
            var a = new GenericAvatar();
            a.Root = Track(new GameObject(name));
            a.Animator = a.Root.AddComponent<Animator>();

            var armature = new GameObject("Armature").transform;
            armature.SetParent(a.Root.transform, false);
            a.Hips = new GameObject("Hips").transform;
            a.Hips.SetParent(armature, false);
            a.Hips.localPosition = new Vector3(0f, 1f, 0f);
            a.Hips.localRotation = GenericAvatar.HipsInitialRotation;
            a.Spine = new GameObject("Spine").transform;
            a.Spine.SetParent(a.Hips, false);
            a.Spine.localPosition = new Vector3(0f, 0.2f, 0f);

            a.Prop = new GameObject("Prop").transform;
            a.Prop.SetParent(a.Root.transform, false);
            a.Prop.localPosition = GenericAvatar.PropInitialPosition;

            var body = new GameObject("Body");
            body.transform.SetParent(a.Root.transform, false);
            a.Mesh = Track(new Mesh { name = "DenAniTestMesh" });
            a.Mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            a.Mesh.triangles = new[] { 0, 1, 2 };
            a.Mesh.AddBlendShapeFrame(GenericAvatar.SmileName, 100f, new[] { Vector3.up * 0.1f, Vector3.zero, Vector3.zero }, null, null);
            a.Body = body.AddComponent<SkinnedMeshRenderer>();
            a.Body.sharedMesh = a.Mesh;
            a.Body.SetBlendShapeWeight(0, GenericAvatar.SmileInitial);

            a.Accessory = new GameObject("Accessory");
            a.Accessory.transform.SetParent(a.Root.transform, false);
            return a;
        }
    }

    /// <summary>チャンネルとカーブの小物。</summary>
    internal static class CoreTestUtil
    {
        public static ChannelId Pos(string path, char axis) => ChannelId.ForBinding(path, typeof(Transform), "m_LocalPosition." + axis);
        public static ChannelId Rot(string path, char axis) => ChannelId.ForBinding(path, typeof(Transform), "m_LocalRotation." + axis);
        public static ChannelId BlendShape(string path, string name) => ChannelId.ForBinding(path, typeof(SkinnedMeshRenderer), "blendShape." + name);
        public static ChannelId Active(string path) => ChannelId.ForBinding(path, typeof(GameObject), "m_IsActive");

        public static ChannelId MuscleByClipName(string clipName)
        {
            Assert.IsTrue(HumanoidChannelNaming.TryGetMuscleIndexByClipName(clipName, out int index), "Unknown muscle " + clipName);
            return ChannelId.Muscle(index);
        }

        /// <summary>腕の Muscle（指ではない）。</summary>
        public static ChannelId ArmMuscle => MuscleByClipName("Left Arm Down-Up");
        /// <summary>指の Muscle。</summary>
        public static ChannelId FingerMuscle => MuscleByClipName("LeftHand.Index.1 Stretched");

        /// <summary>(時刻, 値) の組から ClampedAuto のカーブを作る。</summary>
        public static Curve AutoCurve(params float[] timeValuePairs)
        {
            if (timeValuePairs.Length % 2 != 0) throw new ArgumentException("pairs");
            var c = new Curve();
            for (int i = 0; i < timeValuePairs.Length; i += 2) c.SetKey(new Key(timeValuePairs[i], timeValuePairs[i + 1]));
            c.UpdateAllTangents();
            return c;
        }

        /// <summary>フレームの時刻（60 fps など）。</summary>
        public static float T(int frame, float fps = 60f) => FrameMath.FrameToTime(frame, fps);

        public static EditorCurveBinding FloatBinding(ChannelId channel)
        {
            Assert.IsTrue(Dennokoworks.DenAni.Editor.Core.ClipIO.BindingClassifier.TryGetEditorBinding(channel, out var b), "No binding for " + channel);
            return b;
        }

        /// <summary>
        /// ドキュメントの構造は厳密に、キーの値は許容差で比べる（JsonUtility の float の往復の誤差に備える）。
        /// </summary>
        public static void AssertDocumentsClose(IReadOnlyClipDocument expected, IReadOnlyClipDocument actual, float tolerance = 1e-5f)
        {
            Assert.IsNotNull(actual);
            Assert.AreEqual(expected.Name, actual.Name, "name");
            Assert.AreEqual(expected.TargetGuid, actual.TargetGuid, "target guid");
            Assert.AreEqual(expected.FrameRate, actual.FrameRate, 1e-6f, "frame rate");
            Assert.AreEqual(expected.LengthFrames, actual.LengthFrames, "length");
            Assert.AreEqual(expected.Tracks.Count, actual.Tracks.Count, "track count");
            for (int i = 0; i < expected.Tracks.Count; i++)
            {
                var a = expected.Tracks[i];
                var b = actual.Tracks[i];
                Assert.AreEqual(a.Id, b.Id, "track id");
                Assert.AreEqual(a.Channel, b.Channel, "channel");
                Assert.AreEqual(a.Locked, b.Locked, "locked");
                Assert.AreEqual(a.Passthrough, b.Passthrough, "passthrough");
                Assert.AreEqual(a.Curve.Count, b.Curve.Count, a.Channel + " key count");
                for (int k = 0; k < a.Curve.Count; k++)
                {
                    Assert.AreEqual(a.Curve[k].Time, b.Curve[k].Time, tolerance, $"{a.Channel} key {k} time");
                    Assert.AreEqual(a.Curve[k].Value, b.Curve[k].Value, tolerance, $"{a.Channel} key {k} value");
                    Assert.AreEqual(a.Curve[k].LeftTangentMode, b.Curve[k].LeftTangentMode, $"{a.Channel} key {k} left mode");
                    Assert.AreEqual(a.Curve[k].RightTangentMode, b.Curve[k].RightTangentMode, $"{a.Channel} key {k} right mode");
                }
            }
        }

        /// <summary>カーブのキーの時刻と値（Keyframe の配列）。</summary>
        public static void AssertKeysEqual(AnimationCurve expected, AnimationCurve actual, string message, float tolerance = 1e-5f)
        {
            Assert.IsNotNull(actual, message + ": curve missing");
            Assert.AreEqual(expected.length, actual.length, message + ": key count");
            for (int i = 0; i < expected.length; i++)
            {
                Assert.AreEqual(expected[i].time, actual[i].time, tolerance, $"{message}: key {i} time");
                Assert.AreEqual(expected[i].value, actual[i].value, tolerance, $"{message}: key {i} value");
                Assert.AreEqual(expected[i].inTangent, actual[i].inTangent, tolerance, $"{message}: key {i} inTangent");
                Assert.AreEqual(expected[i].outTangent, actual[i].outTangent, tolerance, $"{message}: key {i} outTangent");
            }
        }
    }
}
