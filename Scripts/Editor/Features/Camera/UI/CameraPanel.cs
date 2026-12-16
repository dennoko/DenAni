using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Preview;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.CameraWork.UI
{
    /// <summary>
    /// カメラと撮影のパネル（P3-CAM-01 / P3-REC-01 の入口。グループ「出力」）。注視点カメラのキー、プレビュー、
    /// Play Mode での連番撮影、静止画の保存。
    /// </summary>
    [DenAniExtension(PanelId, Order = 170)]
    public sealed class CameraPanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.camera";

        public string Id => PanelId;
        public PanelCategory Category => PanelCategory.Output;
        public string TitleKey => "features.panel.camera";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 170;
        public bool IsAvailable(EditSession session) => session != null;

        private static string PresetLabel(string id) => Dennokoworks.DenAni.Editor.UI.UiText.Get("ease.preset." + id);

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var session = context.Session;
            var doc = session.Document;
            root.Add(FeatureUi.Help(L10n.Get("features.camera.help")));

            // ---- カメラのキー ----
            root.Add(FeatureUi.Header("features.camera.section.rig"));
            var focus = new Vector3Field(L10n.Get("features.camera.focus")) { tooltip = FeatureUi.TooltipOf("features.camera.focus") };
            var distance = new FloatField(L10n.Get("features.camera.distance")) { tooltip = FeatureUi.TooltipOf("features.camera.distance") };
            var rotation = new Vector3Field(L10n.Get("features.camera.rotation")) { tooltip = FeatureUi.TooltipOf("features.camera.rotation") };
            var fov = new FloatField(L10n.Get("features.camera.fov")) { tooltip = FeatureUi.TooltipOf("features.camera.fov") };
            root.Add(focus);
            root.Add(distance);
            root.Add(rotation);
            root.Add(fov);

            // 要素ごとの ease（キーの右の区間。キーが無い時刻では、次に打つキーに使う）
            var easeIds = new List<string> { EasePresets.IdNone };
            foreach (var p in EasePresets.All) easeIds.Add(p.Id);
            var easeLabels = easeIds.ConvertAll(PresetLabel);
            var pendingEases = new KeyEase[CameraRigExtension.ElementCount];
            var easeFields = new DropdownField[CameraRigExtension.ElementCount];
            string[] easeKeys = { "features.camera.ease.focus", "features.camera.ease.distance", "features.camera.ease.rotation", "features.camera.ease.fov" };
            for (int i = 0; i < easeFields.Length; i++)
            {
                int element = i;
                var f = new DropdownField(L10n.Get(easeKeys[i]), easeLabels, 0) { tooltip = FeatureUi.TooltipOf(easeKeys[i]) };
                f.RegisterValueChangedCallback(e =>
                {
                    int index = easeLabels.IndexOf(e.newValue);
                    if (index < 0) return;
                    TrySetEaseValue(easeIds[index], out var ease);
                    pendingEases[element] = ease;
                    var rig = CurrentRig(context);
                    float time = Time(context);
                    if (rig != null && rig.HasKeyAt(time))
                    {
                        var after = (CameraRigExtension)rig.CloneDeep();
                        after.SetEase(time, (CameraElement)element, ease);
                        FeatureUi.SetExtension(context, CameraRigExtension.TypeIdValue, after);
                    }
                });
                easeFields[i] = f;
                root.Add(f);
            }

            var status = new Label();
            root.Add(status);

            bool refreshing = false;
            void Refresh()
            {
                refreshing = true;
                try
                {
                    var rig = CurrentRig(context);
                    float time = Time(context);
                    CameraPose pose;
                    bool evaluated = rig != null && rig.TryEvaluate(time, out pose);
                    if (!evaluated) pose = DefaultPose(session);
                    else rig.TryEvaluate(time, out pose);
                    focus.SetValueWithoutNotify(pose.Focus);
                    distance.SetValueWithoutNotify(pose.Distance);
                    rotation.SetValueWithoutNotify(pose.Euler);
                    fov.SetValueWithoutNotify(pose.FieldOfView);
                    bool hasKey = rig != null && rig.HasKeyAt(time);
                    for (int i = 0; i < easeFields.Length; i++)
                    {
                        var ease = hasKey ? rig.GetEase(time, (CameraElement)i) : pendingEases[i];
                        string id = EasePresets.FindId(ease) ?? EasePresets.IdNone;
                        int index = Math.Max(0, easeIds.IndexOf(id));
                        easeFields[i].SetValueWithoutNotify(easeLabels[index]);
                    }
                    status.text = rig == null || !rig.HasKeys
                        ? L10n.Get("features.camera.noKeys")
                        : string.Format(L10n.Get("features.camera.keyCount"), rig.KeyCount) + (hasKey ? "  " + L10n.Get("features.camera.onKey") : string.Empty);
                }
                finally { refreshing = false; }
            }

            CameraPose FieldsPose() => new CameraPose(focus.value, distance.value, rotation.value, fov.value);

            void SetKey(CameraPose pose)
            {
                var rig = CurrentRig(context);
                var after = rig != null ? (CameraRigExtension)rig.CloneDeep() : new CameraRigExtension();
                after.SetKey(Time(context), pose, pendingEases);
                FeatureUi.SetExtension(context, CameraRigExtension.TypeIdValue, after);
                Refresh();
            }

            root.Add(FeatureUi.Row(
                FeatureUi.Button("features.camera.setKey", () => SetKey(FieldsPose())),
                FeatureUi.Button("features.camera.keyFromScene", () =>
                {
                    if (CameraPreview.TryFromSceneView(out var pose)) SetKey(pose);
                    else context.Notify(L10n.Get("features.camera.noSceneView"));
                }),
                FeatureUi.Button("features.camera.removeKey", () =>
                {
                    var rig = CurrentRig(context);
                    if (rig == null || !rig.HasKeyAt(Time(context))) return;
                    var after = (CameraRigExtension)rig.CloneDeep();
                    after.RemoveKey(Time(context));
                    // キーが無くなったら拡張ごと外す（ジャーナルに空のカメラを残さない）
                    FeatureUi.SetExtension(context, CameraRigExtension.TypeIdValue, after.HasKeys ? after : null);
                    Refresh();
                })));

            // ---- プレビュー ----
            root.Add(FeatureUi.Header("features.camera.section.preview"));
            root.Add(FeatureUi.Toggle("features.camera.gizmo", CameraPreview.GizmoEnabled, v => CameraPreview.GizmoEnabled = v));
            var gameToggle = FeatureUi.Toggle("features.camera.gamePreview", CameraPreview.GamePreviewEnabled, v => CameraPreview.GamePreviewEnabled = v);
            root.Add(gameToggle);
            root.Add(FeatureUi.Button("features.camera.alignScene", () =>
            {
                var rig = CurrentRig(context);
                if (rig == null || !rig.TryEvaluate(Time(context), out var pose) || !CameraPreview.AlignSceneView(pose))
                    context.Notify(L10n.Get("features.camera.noKeys"));
            }));

            // ---- 撮影 ----
            root.Add(FeatureUi.Header("features.camera.section.capture"));
            root.Add(FeatureUi.Int("features.camera.width", CameraCaptureSettings.Width, v => CameraCaptureSettings.Width = v));
            root.Add(FeatureUi.Int("features.camera.height", CameraCaptureSettings.Height, v => CameraCaptureSettings.Height = v));
            var folder = new TextField(L10n.Get("features.camera.folder")) { value = CameraCaptureSettings.Folder, isDelayed = true, tooltip = FeatureUi.TooltipOf("features.camera.folder") };
            folder.RegisterValueChangedCallback(e => { CameraCaptureSettings.Folder = e.newValue; folder.SetValueWithoutNotify(CameraCaptureSettings.Folder); });
            root.Add(folder);
            root.Add(FeatureUi.Toggle("features.camera.transparent", CameraCaptureSettings.Transparent, v => CameraCaptureSettings.Transparent = v));
            root.Add(FeatureUi.Toggle("features.camera.avatarOnly", CameraCaptureSettings.AvatarOnly, v => CameraCaptureSettings.AvatarOnly = v));
            bool recorder = RecorderBridge.IsAvailable;
            var useRecorder = FeatureUi.Toggle("features.camera.useRecorder", CameraCaptureSettings.UseRecorder && recorder, v => CameraCaptureSettings.UseRecorder = v);
            var movie = FeatureUi.Toggle("features.camera.movie", CameraCaptureSettings.Movie, v => CameraCaptureSettings.Movie = v);
            useRecorder.SetEnabled(recorder);
            movie.SetEnabled(recorder);
            root.Add(useRecorder);
            root.Add(movie);
            if (!recorder) root.Add(FeatureUi.Help(L10n.Get("features.camera.noRecorder")));
            root.Add(FeatureUi.Int("features.camera.warmup", CameraCaptureSettings.WarmupFrames, v => CameraCaptureSettings.WarmupFrames = v));

            var recStatus = new Label();
            var start = FeatureUi.Button("features.camera.start", () =>
            {
                if (!CameraRecorder.Start(session, out var error)) context.Notify(L10n.Get(error));
            });
            var cancel = FeatureUi.Button("features.camera.cancel", CameraRecorder.Cancel);
            root.Add(FeatureUi.Row(start, cancel));
            root.Add(recStatus);

            // ---- 静止画 ----
            root.Add(FeatureUi.Header("features.camera.section.still"));
            root.Add(FeatureUi.Button("features.camera.saveStill", () =>
            {
                if (CameraStill.Save(session, out var path)) context.Notify(string.Format(L10n.Get("features.camera.stillSaved"), path));
                else context.Notify(L10n.Get("features.camera.stillFailed"));
            }));

            void RefreshRecord()
            {
                var job = CameraRecorder.Job;
                bool active = job.State != CameraRecordState.Idle;
                start.SetEnabled(!active);
                cancel.SetEnabled(active);
                if (active)
                {
                    int total = Math.Max(1, job.EndFrame - job.StartFrame + 1);
                    recStatus.text = job.State == CameraRecordState.WaitingPlay
                        ? L10n.Get("features.camera.rec.waiting")
                        : string.Format(L10n.Get("features.camera.rec.progress"), job.Written, total);
                }
                else recStatus.text = ResultText(job);
                gameToggle.SetValueWithoutNotify(CameraPreview.GamePreviewEnabled);
            }
            root.schedule.Execute(RefreshRecord).Every(300);

            Action<PanelChange> onChanged = change =>
            {
                if ((change & (PanelChange.Document | PanelChange.Time | PanelChange.History)) != 0) Refresh();
            };
            context.Changed += onChanged;
            context.RegisterCleanup(() => context.Changed -= onChanged);
            Refresh();
            RefreshRecord();
            return root;
        }

        private static string ResultText(CameraRecordJob job)
        {
            if (string.IsNullOrEmpty(job.ResultKey)) return string.Empty;
            var arg = job.ResultArg ?? string.Empty;
            if (job.ResultKey == "features.camera.rec.done")
            {
                var parts = arg.Split('|');
                return string.Format(L10n.Get(job.ResultKey), parts.Length > 0 ? parts[0] : "?", parts.Length > 1 ? parts[1] : string.Empty);
            }
            return L10n.Get(job.ResultKey) + (string.IsNullOrEmpty(arg) ? string.Empty : " " + arg);
        }

        private static bool TrySetEaseValue(string id, out KeyEase ease)
        {
            ease = KeyEase.None;
            return EasePresets.TryGet(id, out ease);
        }

        private static CameraRigExtension CurrentRig(PanelContext context) => context.Document?.GetExtension<CameraRigExtension>();

        private static float Time(PanelContext context) => context.CurrentTime;

        private static CameraPose DefaultPose(EditSession session)
        {
            var root = session?.Avatar?.Root;
            Vector3 center = root != null ? root.transform.position + Vector3.up * 1f : Vector3.up;
            if (root != null && AvatarSnapshot.TryGetBounds(root, out var b)) center = b.center;
            return CameraPose.Default(center);
        }
    }
}
