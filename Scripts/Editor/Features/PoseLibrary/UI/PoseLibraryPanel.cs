using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.PoseLibrary.UI
{
    /// <summary>パネルの入力の状態（パネルを作り直しても保つ。エディタを閉じるまで）。</summary>
    internal static class PoseLibraryUiState
    {
        public static PoseParts Parts = PoseParts.All;
        public static float Strength = 100f;
        public static bool Mirror;
        public static string Search = string.Empty;
        public static string Tag = string.Empty;
        public static bool FavoritesOnly;
        public static string SelectedPath;
        public static string SaveName = string.Empty;
        public static string SaveTags = string.Empty;
        public static bool SaveThumbnail = true;
        public static float ImportTime;
        public static int ClipStart;
        public static int ClipEnd = 30;
        public static ClipImportAlignment ClipAlign = ClipImportAlignment.AsIs;
        public static int ClipBlend;
    }

    /// <summary>
    /// ポーズ集のパネル（IM5）と、別クリップの区間を貼る操作（IM6）。優先度: 補助（Scene でなくパネルの操作。保存と適用はボタン、
    /// 詳細は折りたたみ）。計算はすべて <see cref="PoseLibraryOperations"/>、<see cref="PoseLibraryApply"/>、<see cref="ClipImportOperation"/>。
    /// 一覧はサムネイル付きのグリッド（クリックで今のフレームに仮ポーズとして適用。オートキー ON ならキーにする）。
    /// </summary>
    [DenAniExtension(PanelId, Order = 30)]
    public sealed class PoseLibraryPanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.poseLibrary";
        public const int CardSize = 84;

        public string Id => PanelId;
        public PanelCategory Category => PanelCategory.Create;
        public string TitleKey => "features.panel.poseLibrary";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 30;
        public bool IsAvailable(EditSession session) => session != null;

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            if (context?.Session == null) return root;
            var textures = new List<Texture2D>();
            context.RegisterCleanup(() =>
            {
                foreach (var t in textures) if (t != null) UnityEngine.Object.DestroyImmediate(t);
                textures.Clear();
            });

            List<PoseLibraryEntry> entries = null;
            VisualElement grid = null;
            VisualElement detail = null;
            Label message = null;
            PopupField<string> tagField = null;
            var libraryBox = new VisualElement();

            root.Add(BuildParts());
            root.Add(BuildSave(context, () => RefreshAll()));
            root.Add(libraryBox);
            root.Add(BuildImport(context, () => RefreshAll()));
            root.Add(BuildBatchImport(context, () => RefreshAll()));
            root.Add(BuildClipImport(context));

            void Reload()
            {
                entries = PoseFileIO.Scan(DenAniProjectSettings.NormalizePoseFolder(DenAniProjectSettings.instance.PoseLibraryFolder));
            }

            void RefreshAll()
            {
                Reload();
                RebuildLibrary();
            }

            void RebuildLibrary()
            {
                libraryBox.Clear();
                foreach (var t in textures) if (t != null) UnityEngine.Object.DestroyImmediate(t);
                textures.Clear();
                if (entries == null) Reload();

                libraryBox.Add(FeatureUi.Header("features.poseLib.library"));
                var folder = new Label(L10n.Format("features.poseLib.folder", DenAniProjectSettings.NormalizePoseFolder(DenAniProjectSettings.instance.PoseLibraryFolder)));
                folder.style.opacity = 0.7f;
                libraryBox.Add(folder);

                var search = new TextField(L10n.Get("features.poseLib.search")) { value = PoseLibraryUiState.Search, tooltip = FeatureUi.TooltipOf("features.poseLib.search") };
                search.RegisterValueChangedCallback(e =>
                {
                    PoseLibraryUiState.Search = e.newValue;
                    RebuildGrid();
                });
                libraryBox.Add(search);

                var tags = new List<string> { L10n.Get("features.poseLib.tag.any") };
                tags.AddRange(PoseLibraryQuery.CollectTags(entries));
                int tagIndex = Math.Max(0, tags.FindIndex(t => string.Equals(t, PoseLibraryUiState.Tag, StringComparison.OrdinalIgnoreCase)));
                tagField = new PopupField<string>(L10n.Get("features.poseLib.tag"), tags, tagIndex) { tooltip = FeatureUi.TooltipOf("features.poseLib.tag") };
                tagField.RegisterValueChangedCallback(e =>
                {
                    PoseLibraryUiState.Tag = tagField.index <= 0 ? string.Empty : e.newValue;
                    RebuildGrid();
                });
                var fav = FeatureUi.Toggle("features.poseLib.favorites", PoseLibraryUiState.FavoritesOnly, v =>
                {
                    PoseLibraryUiState.FavoritesOnly = v;
                    RebuildGrid();
                });
                libraryBox.Add(FeatureUi.Row(tagField, fav, FeatureUi.Button("features.poseLib.refresh", RefreshAll)));

                libraryBox.Add(BuildApplyOptions());

                message = new Label();
                message.style.opacity = 0.75f;
                message.style.display = DisplayStyle.None;
                libraryBox.Add(message);

                var scroll = new ScrollView(ScrollViewMode.Vertical);
                scroll.style.maxHeight = 320;
                grid = new VisualElement();
                grid.style.flexDirection = FlexDirection.Row;
                grid.style.flexWrap = Wrap.Wrap;
                scroll.Add(grid);
                libraryBox.Add(scroll);

                detail = new VisualElement();
                libraryBox.Add(detail);
                RebuildGrid();
            }

            void RebuildGrid()
            {
                if (grid == null) return;
                grid.Clear();
                foreach (var t in textures) if (t != null) UnityEngine.Object.DestroyImmediate(t);
                textures.Clear();
                var shown = PoseLibraryQuery.FavoritesFirst(PoseLibraryQuery.Filter(entries, PoseLibraryUiState.Search, PoseLibraryUiState.Tag, PoseLibraryUiState.FavoritesOnly));
                message.style.display = shown.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
                message.text = L10n.Get(entries.Count == 0 ? "features.poseLib.empty" : "features.poseLib.noMatch");
                foreach (var e in shown) grid.Add(BuildCard(context, e, textures, () => RebuildGrid(), RefreshAll, () => BuildDetail(context, detail, entries, RefreshAll)));
                BuildDetail(context, detail, entries, RefreshAll);
            }

            RefreshAll();
            return root;
        }

        // ---------------- 部位 ----------------

        private static VisualElement BuildParts()
        {
            var box = new VisualElement();
            var flags = new EnumFlagsField(L10n.Get("features.poseLib.parts"), PoseLibraryUiState.Parts) { tooltip = FeatureUi.TooltipOf("features.poseLib.parts") };
            flags.RegisterValueChangedCallback(e => PoseLibraryUiState.Parts = (PoseParts)e.newValue);
            box.Add(flags);
            Button Preset(string key, PoseParts parts) => FeatureUi.Button(key, () =>
            {
                PoseLibraryUiState.Parts = parts;
                flags.SetValueWithoutNotify(parts);
            });
            box.Add(FeatureUi.Row(Preset("features.poseLib.parts.all", PoseParts.All), Preset("features.poseLib.parts.upper", PoseParts.UpperBody),
                Preset("features.poseLib.parts.fingers", PoseParts.Fingers), Preset("features.poseLib.parts.expression", PoseParts.Expression)));
            return box;
        }

        // ---------------- 保存 ----------------

        private static VisualElement BuildSave(PanelContext context, Action onSaved)
        {
            var box = new Foldout { text = L10n.Get("features.poseLib.save"), value = true };
            var name = new TextField(L10n.Get("features.poseLib.save.name")) { value = PoseLibraryUiState.SaveName, tooltip = FeatureUi.TooltipOf("features.poseLib.save.name") };
            name.RegisterValueChangedCallback(e => PoseLibraryUiState.SaveName = e.newValue);
            var tags = new TextField(L10n.Get("features.poseLib.save.tags")) { value = PoseLibraryUiState.SaveTags, tooltip = FeatureUi.TooltipOf("features.poseLib.save.tags") };
            tags.RegisterValueChangedCallback(e => PoseLibraryUiState.SaveTags = e.newValue);
            box.Add(name);
            box.Add(tags);
            box.Add(FeatureUi.Toggle("features.poseLib.save.thumbnail", PoseLibraryUiState.SaveThumbnail, v => PoseLibraryUiState.SaveThumbnail = v));
            box.Add(FeatureUi.Button("features.poseLib.save.button", () =>
            {
                var result = PoseLibraryApply.SaveCurrent(context.Session, PoseLibraryUiState.SaveName, PoseLibraryUiState.Parts,
                    PoseLibraryOperations.ParseTags(PoseLibraryUiState.SaveTags), PoseLibraryUiState.SaveThumbnail, out string path);
                if (result.Success) context.Notify(L10n.Format("features.poseLib.saved", path));
                else context.Report(result);
                if (result.Success) onSaved?.Invoke();
            }));
            return box;
        }

        // ---------------- 一覧のカード ----------------

        private static VisualElement BuildCard(PanelContext context, PoseLibraryEntry entry, List<Texture2D> textures, Action onSelectionChanged,
            Action onLibraryChanged, Action onDetail)
        {
            var card = new VisualElement { name = "denani-pose-card" };
            card.style.width = CardSize + 8;
            card.style.marginRight = 4;
            card.style.marginBottom = 4;
            card.style.paddingLeft = card.style.paddingRight = card.style.paddingTop = card.style.paddingBottom = 2;
            card.style.borderTopWidth = card.style.borderBottomWidth = card.style.borderLeftWidth = card.style.borderRightWidth = 1;
            var border = entry.AssetPath == PoseLibraryUiState.SelectedPath ? FeatureColors.PoseCardSelected : FeatureColors.PoseCardBorder;
            card.style.borderTopColor = card.style.borderBottomColor = card.style.borderLeftColor = card.style.borderRightColor = border;
            card.tooltip = L10n.Format("features.poseLib.card.tooltip", entry.DisplayName);

            var tex = PoseThumbnails.CreateTexture(entry.File);
            VisualElement picture;
            if (tex != null)
            {
                textures.Add(tex);
                picture = new Image { image = tex, scaleMode = ScaleMode.ScaleToFit };
            }
            else
            {
                var l = new Label(L10n.Get("features.poseLib.noThumb"));
                l.style.unityTextAlign = TextAnchor.MiddleCenter;
                l.style.opacity = 0.5f;
                picture = l;
            }
            picture.style.width = CardSize;
            picture.style.height = CardSize;
            picture.style.backgroundColor = FeatureColors.PoseCardImage;
            card.Add(picture);

            var title = new Label((entry.File.favorite ? "★ " : string.Empty) + entry.DisplayName);
            title.style.overflow = Overflow.Hidden;
            title.style.whiteSpace = WhiteSpace.NoWrap;
            title.style.fontSize = 10;
            card.Add(title);

            card.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                PoseLibraryUiState.SelectedPath = entry.AssetPath;
                ApplyEntry(context, entry, PoseLibraryUiState.Mirror, context.AutoKey);
                onSelectionChanged?.Invoke();
                e.StopPropagation();
            });
            card.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                evt.menu.AppendAction(L10n.Get("features.poseLib.menu.apply"), _ => ApplyEntry(context, entry, PoseLibraryUiState.Mirror, false));
                evt.menu.AppendAction(L10n.Get("features.poseLib.menu.applyKey"), _ => ApplyEntry(context, entry, PoseLibraryUiState.Mirror, true));
                evt.menu.AppendAction(L10n.Get("features.poseLib.menu.applyMirror"), _ => ApplyEntry(context, entry, true, context.AutoKey));
                evt.menu.AppendSeparator();
                evt.menu.AppendAction(L10n.Get("features.poseLib.menu.favorite"), _ =>
                {
                    PoseFileIO.UpdateMetadata(entry.AssetPath, f => f.favorite = !f.favorite);
                    onLibraryChanged?.Invoke();
                });
                evt.menu.AppendAction(L10n.Get("features.poseLib.menu.ping"), _ =>
                {
                    var asset = AssetDatabase.LoadMainAssetAtPath(entry.AssetPath);
                    if (asset != null) EditorGUIUtility.PingObject(asset);
                });
                evt.menu.AppendAction(L10n.Get("features.poseLib.menu.delete"), _ => DeleteEntry(entry, onLibraryChanged));
            }));
            return card;
        }

        private static void ApplyEntry(PanelContext context, PoseLibraryEntry entry, bool mirror, bool asKeys)
        {
            var load = PoseFileIO.Load(entry.AssetPath, out var file);
            if (!load.Success) { context.Report(load); return; }
            var options = new PoseApplyOptions { Parts = PoseLibraryUiState.Parts, Mirror = mirror };
            var result = PoseLibraryApply.Apply(context.Session, file, options, PoseLibraryUiState.Strength / 100f, asKeys);
            context.Report(result);
            if (result.Success && (result.Warnings == null || result.Warnings.Count == 0)) context.Notify(L10n.Format("features.poseLib.applied", entry.DisplayName));
            context.RequestSample();
        }

        private static void DeleteEntry(PoseLibraryEntry entry, Action onLibraryChanged)
        {
            if (!EditorUtility.DisplayDialog(L10n.Get("features.poseLib.menu.delete"), L10n.Format("features.poseLib.delete.confirm", entry.DisplayName),
                    L10n.Get("dialog.ok"), L10n.Get("dialog.cancel"))) return;
            PoseFileIO.Delete(entry.AssetPath);
            if (PoseLibraryUiState.SelectedPath == entry.AssetPath) PoseLibraryUiState.SelectedPath = null;
            onLibraryChanged?.Invoke();
        }

        private static VisualElement BuildApplyOptions()
        {
            var box = new VisualElement();
            var strength = new Slider(L10n.Get("features.poseLib.strength"), 0f, 100f) { showInputField = true, value = PoseLibraryUiState.Strength, tooltip = FeatureUi.TooltipOf("features.poseLib.strength") };
            strength.labelElement.style.minWidth = 90;
            strength.RegisterValueChangedCallback(e => PoseLibraryUiState.Strength = e.newValue);
            box.Add(strength);
            box.Add(FeatureUi.Toggle("features.poseLib.mirror", PoseLibraryUiState.Mirror, v => PoseLibraryUiState.Mirror = v));
            return box;
        }

        private static void BuildDetail(PanelContext context, VisualElement detail, List<PoseLibraryEntry> entries, Action onChanged)
        {
            if (detail == null) return;
            detail.Clear();
            PoseLibraryEntry selected = null;
            foreach (var e in entries) if (e.AssetPath == PoseLibraryUiState.SelectedPath) selected = e;
            if (selected == null) return;
            detail.Add(FeatureUi.Header("features.poseLib.detail"));
            var name = new TextField(L10n.Get("features.poseLib.detail.name")) { value = selected.File.name, tooltip = FeatureUi.TooltipOf("features.poseLib.detail.name") };
            var tags = new TextField(L10n.Get("features.poseLib.detail.tags")) { value = string.Join(", ", selected.File.tags), tooltip = FeatureUi.TooltipOf("features.poseLib.detail.tags") };
            detail.Add(name);
            detail.Add(tags);
            detail.Add(FeatureUi.Row(
                FeatureUi.Button("features.poseLib.detail.update", () =>
                {
                    var r = PoseFileIO.UpdateMetadata(selected.AssetPath, f =>
                    {
                        f.name = name.value;
                        f.tags = PoseLibraryOperations.ParseTags(tags.value);
                    });
                    context.Report(r);
                    onChanged?.Invoke();
                }),
                FeatureUi.Button("features.poseLib.detail.delete", () => DeleteEntry(selected, onChanged))));
        }

        // ---------------- .anim からの取り込み ----------------

        private static VisualElement BuildImport(PanelContext context, Action onSaved)
        {
            var box = new Foldout { text = L10n.Get("features.poseLib.import"), value = false };
            var clip = new ObjectField(L10n.Get("features.poseLib.import.clip")) { objectType = typeof(AnimationClip), allowSceneObjects = false, tooltip = FeatureUi.TooltipOf("features.poseLib.import.clip") };
            box.Add(clip);
            box.Add(FeatureUi.Float("features.poseLib.import.time", PoseLibraryUiState.ImportTime, v => PoseLibraryUiState.ImportTime = Mathf.Max(0f, v)));
            box.Add(FeatureUi.Button("features.poseLib.import.button", () =>
            {
                var c = clip.value as AnimationClip;
                if (c == null) { context.Report(OperationResult.Error(PoseLibraryOperations.NoClipKey)); return; }
                var file = PoseLibraryOperations.FromClip(c, PoseLibraryUiState.ImportTime, PoseLibraryUiState.Parts, string.IsNullOrWhiteSpace(PoseLibraryUiState.SaveName) ? c.name : PoseLibraryUiState.SaveName,
                    context.Session.Avatar != null && context.Session.Avatar.IsAlive ? context.Session.Avatar.Root : null);
                if (file == null) { context.Report(OperationResult.Error(PoseLibraryOperations.ClipNoValuesKey)); return; }
                foreach (var t in PoseLibraryOperations.ParseTags(PoseLibraryUiState.SaveTags)) PoseLibraryOperations.AddTag(file, t);
                var r = PoseFileIO.SaveNew(file, out string path);
                if (r.Success) context.Notify(L10n.Format("features.poseLib.saved", path));
                else context.Report(r);
                if (r.Success) onSaved?.Invoke();
            }));
            return box;
        }

        // ---------------- .anim の一括取り込み ----------------

        private static VisualElement BuildBatchImport(PanelContext context, Action onSaved)
        {
            var box = new Foldout { text = L10n.Get("features.poseLib.batch"), value = false };
            var count = new Label();
            count.style.opacity = 0.75f;
            count.style.whiteSpace = WhiteSpace.Normal;
            var button = FeatureUi.Button("features.poseLib.batch.button", () =>
            {
                var result = ImportSelected(context);
                if (result == null) return;
                context.Notify(L10n.Format("features.poseLib.batch.done", result.Saved.Count, result.Empty.Count, result.Failed.Count));
                if (result.Saved.Count > 0) onSaved?.Invoke();
            });
            void UpdateCount()
            {
                int n = PoseBatchImport.SelectedClips().Length;
                count.text = L10n.Format("features.poseLib.batch.count", n);
                button.SetEnabled(n > 0);
            }
            box.Add(count);
            box.Add(button);
            Selection.selectionChanged += UpdateCount;
            context.RegisterCleanup(() => Selection.selectionChanged -= UpdateCount);
            UpdateCount();
            return box;
        }

        /// <summary>選択中のクリップを、上の「部位」「タグ」「時刻」の指定で取り込む。何も選んでいなければ null。</summary>
        private static PoseBatchImportResult ImportSelected(PanelContext context)
        {
            var clips = PoseBatchImport.SelectedClips();
            if (clips.Length == 0) return null;
            var avatar = context.Session.Avatar;
            try
            {
                AssetDatabase.StartAssetEditing();
                return PoseBatchImport.Run(clips, PoseLibraryUiState.ImportTime, PoseLibraryUiState.Parts,
                    PoseLibraryOperations.ParseTags(PoseLibraryUiState.SaveTags), avatar != null && avatar.IsAlive ? avatar.Root : null,
                    (i, total, name) => !EditorUtility.DisplayCancelableProgressBar(L10n.Get("features.poseLib.batch"), name, (float)i / total));
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
            }
        }

        // ---------------- クリップの区間（IM6） ----------------

        private static VisualElement BuildClipImport(PanelContext context)
        {
            var box = new Foldout { text = L10n.Get("features.clipImport"), value = false };
            var clip = new ObjectField(L10n.Get("features.clipImport.clip")) { objectType = typeof(AnimationClip), allowSceneObjects = false, tooltip = FeatureUi.TooltipOf("features.clipImport.clip") };
            var start = FeatureUi.Int("features.clipImport.start", PoseLibraryUiState.ClipStart, v => PoseLibraryUiState.ClipStart = Math.Max(0, v));
            var end = FeatureUi.Int("features.clipImport.end", PoseLibraryUiState.ClipEnd, v => PoseLibraryUiState.ClipEnd = Math.Max(0, v));
            clip.RegisterValueChangedCallback(e =>
            {
                if (e.newValue is AnimationClip c) SetWhole(c, start, end);
            });
            box.Add(clip);
            box.Add(start);
            box.Add(end);
            box.Add(FeatureUi.Button("features.clipImport.whole", () =>
            {
                if (clip.value is AnimationClip c) SetWhole(c, start, end);
            }));
            var align = new EnumField(L10n.Get("features.clipImport.align"), PoseLibraryUiState.ClipAlign) { tooltip = FeatureUi.TooltipOf("features.clipImport.align") };
            align.RegisterValueChangedCallback(e => PoseLibraryUiState.ClipAlign = (ClipImportAlignment)e.newValue);
            box.Add(align);
            box.Add(FeatureUi.Int("features.clipImport.blend", PoseLibraryUiState.ClipBlend, v => PoseLibraryUiState.ClipBlend = Math.Max(0, v)));
            box.Add(FeatureUi.Button("features.clipImport.button", () =>
            {
                var session = context.Session;
                var options = new ClipImportOptions
                {
                    SourceStartFrame = PoseLibraryUiState.ClipStart,
                    SourceEndFrame = PoseLibraryUiState.ClipEnd,
                    DestinationFrame = session.Viewport.Time.CurrentFrame,
                    Alignment = PoseLibraryUiState.ClipAlign,
                    BlendFrames = PoseLibraryUiState.ClipBlend,
                    Parts = PoseLibraryUiState.Parts,
                };
                var result = ClipImportOperation.Run(session, clip.value as AnimationClip, options);
                context.Report(result);
                if (result.Executed) context.Notify(L10n.Format("features.clipImport.done", options.DestinationFrame));
                context.RequestSample();
            }));
            return box;
        }

        private static void SetWhole(AnimationClip clip, IntegerField start, IntegerField end)
        {
            PoseLibraryUiState.ClipStart = 0;
            PoseLibraryUiState.ClipEnd = Mathf.Max(1, Mathf.RoundToInt(clip.length * (clip.frameRate > 0f ? clip.frameRate : 60f)));
            start.SetValueWithoutNotify(PoseLibraryUiState.ClipStart);
            end.SetValueWithoutNotify(PoseLibraryUiState.ClipEnd);
        }
    }
}
