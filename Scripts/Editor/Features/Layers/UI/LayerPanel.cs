using System;
using System.Collections.Generic;
using System.Text;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;
using Dennokoworks.DenAni.Editor.UI;

namespace Dennokoworks.DenAni.Editor.Features.Layers.UI
{
    /// <summary>
    /// レイヤーのパネル（P2-LAY-01〜06。WP5b）: 追加（空 / クリップから）、削除、並べ替え、ウェイト、モード、マスク、ミュート、ソロ、
    /// 今の仮ポーズをレイヤーにキー、統合。計算と変更はすべて <see cref="LayerOperations"/> と <see cref="MergeLayersOperation"/>。
    /// 一覧は上の段（後から合成される段）を先に表示する。
    /// </summary>
    [DenAniExtension(PanelId, Order = 100)]
    public sealed class LayerPanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.layers";

        public string Id => PanelId;
        /// <summary>右パネルのグループ（UI_UX_PLAN.md §4.7）。</summary>
        public PanelCategory Category => PanelCategory.Refine;
        public string TitleKey => "features.panel.layers";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 100;
        public bool IsAvailable(EditSession session) => session != null;

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            if (context?.Session == null) return root;

            var notice = FeatureUi.Help(L10n.Get(LayerOperations.SessionOnlyNoticeKey));
            root.Add(notice);

            // 追加
            root.Add(FeatureUi.Header("features.layers.add"));
            var name = new TextField(L10n.Get("features.layers.name")) { value = L10n.Get("features.layers.defaultName"), tooltip = FeatureUi.TooltipOf("features.layers.name") };
            var mode = new EnumField(L10n.Get("features.layers.mode"), LayerBlendMode.Override) { tooltip = FeatureUi.TooltipOf("features.layers.mode") };
            root.Add(name);
            root.Add(mode);
            root.Add(FeatureUi.Button("features.layers.addEmpty", () =>
                FeatureUi.Run(context, LayerOperations.AddLayer(context.Document, name.value, (LayerBlendMode)mode.value))));
            var clip = new ObjectField(L10n.Get("features.layers.clip")) { objectType = typeof(AnimationClip), allowSceneObjects = false, tooltip = FeatureUi.TooltipOf("features.layers.clip") };
            root.Add(clip);
            root.Add(FeatureUi.Button("features.layers.addFromClip", () =>
            {
                var avatarRoot = context.Session?.Avatar?.Root;
                FeatureUi.Run(context, LayerOperations.AddLayerFromClip(context.Document, clip.value as AnimationClip, avatarRoot, (LayerBlendMode)mode.value));
            }));

            // 一覧
            root.Add(FeatureUi.Header("features.layers.list"));
            var empty = new Label(L10n.Get(LayerOperations.NoLayersKey));
            root.Add(empty);
            // 合成の表示（P2-LAY-10）: 寄与しているレイヤーの数とソロの状態
            var summary = new Label { tooltip = L10n.Get("features.layers.summary.tooltip") };
            summary.style.marginBottom = 2;
            root.Add(summary);
            var clearSolo = FeatureUi.Button("features.layers.clearSolo", () =>
            {
                var ext = context.Document?.GetExtension<LayerSetExtension>();
                if (ext == null) return;
                var composite = new Dennokoworks.DenAni.Model.Commands.CompositeCommand("cmd.layer.properties");
                foreach (var l in ext.Layers)
                {
                    if (!l.Properties.Solo) continue;
                    var cmd = LayerPropertiesCommand.Create(context.Document, l.Id, l.Properties.WithSolo(false));
                    if (cmd != null) composite.Add(cmd);
                }
                if (!composite.IsEmpty && context.Execute(composite)) context.RequestSample();
            });
            root.Add(clearSolo);
            var list = new VisualElement();
            root.Add(list);
            var mergeAll = FeatureUi.Button("features.layers.mergeAll", () => FeatureUi.Run(context, MergeLayersOperation.Build(context.Document)));
            root.Add(mergeAll);
            root.Add(PoseBlendSection.Create(context));
            root.Add(FlattenPreviewSection.Create(context));

            var rows = new Dictionary<int, LayerRow>();
            string signature = null;
            void Refresh()
            {
                var doc = context.Document;
                if (doc == null) return;
                var layers = LayerOperations.GetLayers(doc);
                bool has = layers.Count > 0;
                notice.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
                empty.style.display = has ? DisplayStyle.None : DisplayStyle.Flex;
                mergeAll.SetEnabled(has);
                var layerSet = doc.GetExtension<LayerSetExtension>();
                int soloCount = LayerStatus.CountSolo(layerSet);
                summary.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
                summary.text = L10n.Format("features.layers.summary", LayerStatus.CountActive(layerSet), layers.Count, soloCount);
                clearSolo.style.display = soloCount > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                string sig = Signature(layers);
                if (sig != signature)
                {
                    signature = sig;
                    list.Clear();
                    rows.Clear();
                    for (int i = layers.Count - 1; i >= 0; i--)
                    {
                        var row = new LayerRow(context, layers[i].Id);
                        rows[layers[i].Id] = row;
                        list.Add(row.Root);
                    }
                }
                for (int i = 0; i < layers.Count; i++)
                    if (rows.TryGetValue(layers[i].Id, out var row)) row.Update(layers[i], i, layers.Count, LayerStatus.KindOf(layerSet, layers[i]));
            }
            context.Changed += change =>
            {
                if ((change & (PanelChange.Document | PanelChange.History)) != 0) Refresh();
            };
            Refresh();
            return root;
        }

        /// <summary>レイヤーの並び（ID の列）。変わったら行を作り直す。</summary>
        public static string Signature(IReadOnlyList<AnimationLayer> layers)
        {
            var sb = new StringBuilder();
            foreach (var l in layers) sb.Append(l.Id).Append(',');
            return sb.ToString();
        }

        /// <summary>除外するパスの入力（改行かカンマ区切り）を分ける。空白は詰め、空と重複は除く。</summary>
        public static List<string> ParsePaths(string text)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(text)) return result;
            foreach (var part in text.Split(new[] { '\n', '\r', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = part.Trim().Trim('/');
                if (p.Length > 0 && !result.Contains(p)) result.Add(p);
            }
            return result;
        }

        /// <summary>マスクの部位を 1 つ切り替えたマスク。</summary>
        public static LayerMaskData WithPart(LayerMaskData mask, HumanPart part, bool included) => (mask ?? LayerMaskData.All).WithPart(part, included);

        /// <summary>マスクの「Humanoid 以外」と除外パスを変えたマスク。</summary>
        public static LayerMaskData WithNonHumanoid(LayerMaskData mask, bool includeNonHumanoid, IEnumerable<string> excludedPaths)
        {
            mask = mask ?? LayerMaskData.All;
            return new LayerMaskData(mask.HumanParts, includeNonHumanoid, excludedPaths ?? mask.ExcludedPaths);
        }

        /// <summary>マスクで選べる部位（ビットのあるもの）。</summary>
        public static IEnumerable<HumanPart> MaskParts()
        {
            foreach (HumanPart p in Enum.GetValues(typeof(HumanPart)))
                if ((LayerMaskData.Bit(p) & LayerMaskData.AllHumanParts) != 0) yield return p;
        }

        /// <summary>1 つのレイヤーの行。</summary>
        private sealed class LayerRow
        {
            private readonly PanelContext m_Context;
            private readonly int m_Id;
            private readonly Label m_Title;
            private readonly Label m_Status;
            private readonly VisualElement m_WeightFill;
            private readonly TextField m_Name;
            private readonly EnumField m_Mode;
            private readonly Slider m_Weight;
            private readonly Toggle m_Mute;
            private readonly Toggle m_Solo;
            private readonly IntegerField m_RefFrame;
            private readonly Button m_Up;
            private readonly Button m_Down;
            private readonly Dictionary<HumanPart, Toggle> m_Parts = new Dictionary<HumanPart, Toggle>();
            private readonly Toggle m_NonHumanoid;
            private readonly TextField m_Excluded;
            private string m_WeightInteraction;
            private int m_Serial;
            private bool m_Dragging;

            public LayerRow(PanelContext context, int id)
            {
                m_Context = context;
                m_Id = id;
                Root = new VisualElement();
                Root.style.borderTopWidth = 1;
                Root.style.borderTopColor = UiColors.Separator;
                Root.style.paddingTop = 2;
                Root.style.marginBottom = 4;

                m_Title = new Label();
                m_Title.style.unityFontStyleAndWeight = FontStyle.Bold;
                Root.Add(m_Title);

                // 合成の表示: 状態（寄与している / ミュート / ソロの外 / ウェイト 0）とウェイトの細いバー
                m_Status = new Label { tooltip = L10n.Get("features.layers.status.tooltip") };
                Root.Add(m_Status);
                var bar = new VisualElement { tooltip = L10n.Get("features.layers.weightBar.tooltip") };
                bar.style.height = 3;
                bar.style.marginBottom = 2;
                bar.style.backgroundColor = FeatureColors.LayerWeightTrack;
                m_WeightFill = new VisualElement();
                m_WeightFill.style.height = 3;
                m_WeightFill.style.backgroundColor = FeatureColors.LayerWeightFill;
                bar.Add(m_WeightFill);
                Root.Add(bar);

                m_Name = new TextField(L10n.Get("features.layers.name")) { isDelayed = true, tooltip = FeatureUi.TooltipOf("features.layers.name") };
                m_Name.RegisterValueChangedCallback(e => Run(LayerOperations.Rename(Doc, m_Id, e.newValue)));
                Root.Add(m_Name);

                m_Mode = new EnumField(L10n.Get("features.layers.mode"), LayerBlendMode.Override) { tooltip = FeatureUi.TooltipOf("features.layers.mode") };
                m_Mode.RegisterValueChangedCallback(e => Run(LayerOperations.SetMode(Doc, m_Id, (LayerBlendMode)e.newValue)));
                Root.Add(m_Mode);

                m_Weight = new Slider(L10n.Get("features.layers.weight"), 0f, 1f) { showInputField = true, tooltip = FeatureUi.TooltipOf("features.layers.weight") };
                m_Weight.RegisterCallback<PointerDownEvent>(_ => { m_Dragging = true; m_WeightInteraction = NewInteraction(); }, TrickleDown.TrickleDown);
                m_Weight.RegisterCallback<PointerUpEvent>(_ => EndDrag(), TrickleDown.TrickleDown);
                m_Weight.RegisterCallback<PointerCaptureOutEvent>(_ => EndDrag(), TrickleDown.TrickleDown);
                m_Weight.RegisterValueChangedCallback(e =>
                {
                    string interaction = m_Dragging && m_WeightInteraction != null ? m_WeightInteraction : NewInteraction();
                    Run(LayerOperations.SetWeight(Doc, m_Id, e.newValue, interaction), notify: false);
                });
                Root.Add(m_Weight);

                m_Mute = new Toggle(L10n.Get("features.layers.mute")) { tooltip = FeatureUi.TooltipOf("features.layers.mute") };
                m_Mute.RegisterValueChangedCallback(e => Run(LayerOperations.SetMuted(Doc, m_Id, e.newValue)));
                m_Solo = new Toggle(L10n.Get("features.layers.solo")) { tooltip = FeatureUi.TooltipOf("features.layers.solo") };
                m_Solo.RegisterValueChangedCallback(e => Run(LayerOperations.SetSolo(Doc, m_Id, e.newValue)));
                Root.Add(FeatureUi.Row(m_Mute, m_Solo));

                m_RefFrame = new IntegerField(L10n.Get("features.layers.additiveReference")) { isDelayed = true, tooltip = FeatureUi.TooltipOf("features.layers.additiveReference") };
                m_RefFrame.RegisterValueChangedCallback(e =>
                    Run(LayerOperations.SetAdditiveReferenceTime(Doc, m_Id, FeatureUi.FrameToTime(Doc, Math.Max(0, e.newValue)))));
                Root.Add(m_RefFrame);

                m_Up = FeatureUi.Button("features.layers.up", () => Move(+1));
                m_Down = FeatureUi.Button("features.layers.down", () => Move(-1));
                Root.Add(FeatureUi.Row(m_Up, m_Down,
                    FeatureUi.Button("features.layers.remove", () => Run(LayerOperations.RemoveLayer(Doc, m_Id))),
                    FeatureUi.Button("features.layers.mergeDown", () => Run(MergeLayersOperation.Build(Doc, m_Id))),
                    FeatureUi.Button("features.layers.keyOverrides", KeyOverrides)));

                // マスク
                var mask = new Foldout { text = L10n.Get("features.layers.mask"), value = false, tooltip = FeatureUi.TooltipOf("features.layers.mask") };
                var parts = FeatureUi.Row();
                foreach (var part in MaskParts())
                {
                    var p = part;
                    string partKey = "ui.part." + p;
                    string partName = Dennokoworks.DenAni.Editor.UI.UiText.Get(partKey); // 部位名は UI の表（"ui.part.*"）。無ければ下の名前
                    if (partName == partKey) partName = ObjectNames.NicifyVariableName(p.ToString());
                    var t = new Toggle(partName) { tooltip = L10n.Format("features.layers.mask.part.tooltip", partName) };
                    t.RegisterValueChangedCallback(e => SetMask(m => WithPart(m, p, e.newValue)));
                    m_Parts[p] = t;
                    parts.Add(t);
                }
                mask.Add(parts);
                m_NonHumanoid = new Toggle(L10n.Get("features.layers.mask.nonHumanoid")) { tooltip = FeatureUi.TooltipOf("features.layers.mask.nonHumanoid") };
                m_NonHumanoid.RegisterValueChangedCallback(e => SetMask(m => WithNonHumanoid(m, e.newValue, null)));
                mask.Add(m_NonHumanoid);
                m_Excluded = new TextField(L10n.Get("features.layers.mask.excludedPaths")) { multiline = true, isDelayed = true, tooltip = FeatureUi.TooltipOf("features.layers.mask.excludedPaths") };
                m_Excluded.RegisterValueChangedCallback(e => SetMask(m => WithNonHumanoid(m, m.IncludeNonHumanoid, ParsePaths(e.newValue))));
                mask.Add(m_Excluded);
                Root.Add(mask);
            }

            public VisualElement Root { get; }

            private IReadOnlyClipDocument Doc => m_Context.Document;

            private string NewInteraction() => "layers.weight." + m_Id + "." + (++m_Serial) + "." + Environment.TickCount;

            private void EndDrag()
            {
                m_Dragging = false;
                m_WeightInteraction = null;
            }

            /// <summary>表示を今のレイヤーに合わせる（操作中のウェイトは上書きしない）。</summary>
            public void Update(AnimationLayer layer, int index, int count, LayerStatusKind status)
            {
                var p = layer.Properties;
                m_Title.text = $"#{index + 1}  {p.Name}  ({layer.Tracks.Count} {L10n.Get("features.layers.tracks")})";
                m_Status.text = L10n.Get(LayerStatus.LabelKey(status)) + $"  w={p.Weight:0.##}";
                m_Status.style.color = status == LayerStatusKind.Active ? FeatureColors.LayerStatusActive : FeatureColors.LayerStatusInactive;
                m_WeightFill.style.width = Length.Percent(p.Weight * 100f);
                Root.style.opacity = status == LayerStatusKind.Active ? 1f : 0.6f;
                m_Name.SetValueWithoutNotify(p.Name);
                m_Mode.SetValueWithoutNotify(p.Mode);
                if (!m_Dragging) m_Weight.SetValueWithoutNotify(p.Weight);
                m_Mute.SetValueWithoutNotify(p.Muted);
                m_Solo.SetValueWithoutNotify(p.Solo);
                m_RefFrame.SetValueWithoutNotify(FeatureUi.TimeToFrame(Doc, p.AdditiveReferenceTime));
                m_RefFrame.style.display = p.Mode == LayerBlendMode.Additive ? DisplayStyle.Flex : DisplayStyle.None;
                m_Up.SetEnabled(index < count - 1);
                m_Down.SetEnabled(index > 0);
                foreach (var kv in m_Parts) kv.Value.SetValueWithoutNotify(p.Mask.IncludesPart(kv.Key));
                m_NonHumanoid.SetValueWithoutNotify(p.Mask.IncludeNonHumanoid);
                m_Excluded.SetValueWithoutNotify(string.Join("\n", p.Mask.ExcludedPaths));
            }

            private void Move(int delta)
            {
                var ext = Doc?.GetExtension<LayerSetExtension>();
                if (ext == null) return;
                int index = ext.IndexOf(m_Id);
                if (index < 0) return;
                int target = Mathf.Clamp(index + delta, 0, ext.Count - 1);
                if (target != index) Run(LayerOperations.MoveLayer(Doc, m_Id, target));
            }

            private void SetMask(Func<LayerMaskData, LayerMaskData> change)
            {
                var layer = Doc?.GetExtension<LayerSetExtension>()?.Find(m_Id);
                if (layer == null) return;
                Run(LayerOperations.SetMask(Doc, m_Id, change(layer.Properties.Mask)));
            }

            private void KeyOverrides()
            {
                var session = m_Context.Session;
                var layer = Doc?.GetExtension<LayerSetExtension>()?.Find(m_Id);
                if (session == null || layer == null) return;
                if (!session.Overrides.HasPending && !session.Overrides.HasInteraction)
                {
                    m_Context.Notify(L10n.Get("features.layers.noOverrides"));
                    return;
                }
                var result = LayerOperations.CommitOverridesToLayer(session, m_Id);
                FeatureUi.Report(m_Context, result);
                if (result.Success && (layer.Properties.Mode != LayerBlendMode.Override || layer.Properties.Weight < 1f))
                    m_Context.Notify(L10n.Get("layers.commitNonOverrideWarning"));
                m_Context.RequestSample();
            }

            private void Run(FeatureOperationResult result, bool notify = true)
            {
                if (notify) FeatureUi.Run(m_Context, result);
                else if (m_Context.Session != null && FeatureOperations.Run(m_Context.Session, result)) m_Context.RequestSample();
            }
        }
    }
}
