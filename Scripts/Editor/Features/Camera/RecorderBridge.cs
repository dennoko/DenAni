using System;
using System.Reflection;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.CameraWork
{
    /// <summary>
    /// Unity Recorder（com.unity.recorder。任意の依存）をリフレクションで使う。asmdef は参照しないので、パッケージが無くてもコンパイルでき、
    /// 無いときは <see cref="IsAvailable"/> が false になる。API の差で失敗したら <see cref="TryStart"/> は false を返し、呼び出し側が自前の連番 PNG に切り替える。
    /// </summary>
    internal static class RecorderBridge
    {
        private const string AssemblyName = "Unity.Recorder.Editor";
        private static object s_Controller;

        private static Type FindType(string name) => Type.GetType(name + ", " + AssemblyName, false);

        public static bool IsAvailable => FindType("UnityEditor.Recorder.RecorderController") != null && FindType("UnityEditor.Recorder.ImageRecorderSettings") != null;

        public static bool IsRecording
        {
            get
            {
                if (s_Controller == null) return false;
                try { return (bool)s_Controller.GetType().GetMethod("IsRecording").Invoke(s_Controller, null); }
                catch (Exception) { return false; }
            }
        }

        /// <summary>録画を始める（Play Mode 中に呼ぶ）。outputPathWithoutExtension は拡張子なしの出力先（連番画像は末尾に &lt;Frame&gt; を付ける）。</summary>
        public static bool TryStart(string outputPathWithoutExtension, int width, int height, float fps, bool movie, out string error)
        {
            error = null;
            try
            {
                var settingsType = FindType("UnityEditor.Recorder.RecorderControllerSettings");
                var controllerType = FindType("UnityEditor.Recorder.RecorderController");
                var recorderType = FindType(movie ? "UnityEditor.Recorder.MovieRecorderSettings" : "UnityEditor.Recorder.ImageRecorderSettings");
                var gameInputType = FindType("UnityEditor.Recorder.Input.GameViewInputSettings");
                if (settingsType == null || controllerType == null || recorderType == null || gameInputType == null)
                {
                    error = "Recorder types not found";
                    return false;
                }
                var controllerSettings = ScriptableObject.CreateInstance(settingsType);
                var recorder = ScriptableObject.CreateInstance(recorderType);
                Set(recorder, "name", "DenAni Camera");
                Set(recorder, "Enabled", true);
                Set(recorder, "OutputFile", outputPathWithoutExtension + (movie ? string.Empty : "_<Frame>"));
                if (movie)
                {
                    var formatType = FindType("UnityEditor.Recorder.VideoRecorderOutputFormat");
                    if (formatType != null) Set(recorder, "OutputFormat", Enum.Parse(formatType, "MP4"));
                }
                else
                {
                    var formatType = recorderType.GetNestedType("ImageRecorderOutputFormat");
                    if (formatType != null) Set(recorder, "OutputFormat", Enum.Parse(formatType, "PNG"));
                    Set(recorder, "CaptureAlpha", true);
                }
                var input = Activator.CreateInstance(gameInputType);
                Set(input, "OutputWidth", width);
                Set(input, "OutputHeight", height);
                // 入力の設定の名前は版で違う（imageInputSettings / ImageInputSettings）
                if (!Set(recorder, "imageInputSettings", input)) Set(recorder, "ImageInputSettings", input);

                Invoke(controllerSettings, "AddRecorderSettings", recorder);
                Invoke(controllerSettings, "SetRecordModeToManual");
                Set(controllerSettings, "FrameRate", fps);
                Set(controllerSettings, "CapFrameRate", true);

                s_Controller = Activator.CreateInstance(controllerType, controllerSettings);
                Invoke(s_Controller, "PrepareRecording");
                Invoke(s_Controller, "StartRecording");
                return true;
            }
            catch (Exception e)
            {
                error = e.InnerException != null ? e.InnerException.Message : e.Message;
                s_Controller = null;
                return false;
            }
        }

        public static void Stop()
        {
            if (s_Controller == null) return;
            try { Invoke(s_Controller, "StopRecording"); }
            catch (Exception e) { Debug.LogWarning("[DenAni] Failed to stop Recorder: " + e.Message); }
            s_Controller = null;
        }

        private static bool Set(object target, string name, object value)
        {
            if (target == null) return false;
            const BindingFlags f = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var t = target.GetType();
            var p = t.GetProperty(name, f);
            if (p != null && p.CanWrite)
            {
                p.SetValue(target, p.PropertyType.IsInstanceOfType(value) ? value : Convert.ChangeType(value, p.PropertyType));
                return true;
            }
            var field = t.GetField(name, f);
            if (field != null)
            {
                field.SetValue(target, value);
                return true;
            }
            return false;
        }

        private static object Invoke(object target, string method, params object[] args)
        {
            var m = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (m == null) throw new MissingMethodException(target.GetType().Name, method);
            return m.Invoke(target, args);
        }
    }
}
