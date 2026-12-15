using System;
using System.Collections.Generic;
using System.IO;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Session;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// 開始画面（P1-SES-01〜03、UI_UX_PLAN.md UX6）。アバターを選んで、主ボタン 2 つ（新しいクリップで始める / クリップを開く）のどちらかで始める。
    /// <list type="bullet">
    /// <item>アバターは Hierarchy の選択から自動で入る（空か、前に自動で入れたときだけ。<see cref="StartScreenRules.ShouldAdoptSelection"/>）</item>
    /// <item>新しいクリップの保存先は自動（<see cref="StartScreenRules.NewClipPath"/>）。既存のクリップは既定の編集のしかた（直接）で開き、
    ///   書き込めないクリップなら派生にする（<see cref="StartScreenRules.ResolveOpenMode"/>）</item>
    /// <item>編集のしかたと保存先は「詳細設定」（既定で閉じる）</item>
    /// <item>復旧できるジャーナルがあれば、いちばん上に目立つように出す。開始前の検査の結果は下に出す</item>
    /// </list>
    /// </summary>
    public sealed class TargetSelectView : VisualElement
    {
        /// <summary>「新しいクリップで始める」ボタンの名前（テスト用）。</summary>
        public const string NewClipButtonName = "denani-start-new";
        /// <summary>「クリップを開く」ボタンの名前（テスト用）。</summary>
        public const string OpenButtonName = "denani-start-open";
        /// <summary>「詳細設定」の Foldout の名前（テスト用）。</summary>
        public const string AdvancedName = "denani-start-advanced";

        private readonly ObjectField m_Avatar;
        private readonly Label m_AvatarHint;
        private readonly Button m_NewClip;
        private readonly DropdownField m_Sources;
        private readonly ObjectField m_Clip;
        private readonly Button m_Open;
        private readonly Foldout m_Advanced;
        private readonly DropdownField m_Mode;
        private readonly TextField m_DerivedPath;
        private readonly TextField m_NewPath;
        private readonly VisualElement m_Issues;
        private readonly Action<string> m_Notify;
        private List<ClipSource> m_ClipSources = new List<ClipSource>();
        private bool m_NewPathEdited;
        private bool m_DerivedPathEdited;
        private bool m_AvatarAutoFilled;

        private static readonly EditTargetMode[] s_Modes = { EditTargetMode.Direct, EditTargetMode.Derived };

        public TargetSelectView(Action<string> notify)
        {
            m_Notify = notify;
            style.paddingLeft = 8;
            style.paddingRight = 8;
            style.paddingTop = 8;
            var title = new Label(UiText.Get("ui.target.title"));
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.fontSize = 14;
            title.style.marginBottom = 8;
            Add(title);

            AddRecovery();

            // アバター
            m_Avatar = new ObjectField(UiText.Get("ui.target.avatar"))
            {
                objectType = typeof(GameObject),
                allowSceneObjects = true,
                tooltip = UiText.Get("ui.target.avatar.tooltip"),
            };
            m_Avatar.RegisterValueChangedCallback(e =>
            {
                m_AvatarAutoFilled = false;
                var root = SessionService.ResolveAvatarRoot(e.newValue as GameObject);
                if (root != e.newValue) m_Avatar.SetValueWithoutNotify(root);
                OnAvatarChanged();
            });
            Add(m_Avatar);
            m_AvatarHint = new Label(UiText.Get("ui.target.avatarHint"));
            m_AvatarHint.style.opacity = 0.7f;
            m_AvatarHint.style.whiteSpace = WhiteSpace.Normal;
            m_AvatarHint.style.marginLeft = 4;
            m_AvatarHint.style.marginBottom = 4;
            Add(m_AvatarHint);

            // 主ボタン 1: 新しいクリップで始める
            m_NewClip = PrimaryButton(StartNewClip, "ui.target.newClip");
            m_NewClip.name = NewClipButtonName;
            m_NewClip.style.marginTop = 8;
            Add(m_NewClip);

            // 既存のクリップ
            var openHeader = new Label(UiText.Get("ui.target.openSection"));
            openHeader.style.unityFontStyleAndWeight = FontStyle.Bold;
            openHeader.style.marginTop = 12;
            openHeader.style.marginBottom = 2;
            Add(openHeader);

            m_Sources = new DropdownField(UiText.Get("ui.target.fromController")) { tooltip = UiText.Get("ui.target.fromController.tooltip") };
            m_Sources.RegisterValueChangedCallback(_ =>
            {
                int i = m_Sources.index;
                if (i >= 0 && i < m_ClipSources.Count) m_Clip.value = m_ClipSources[i].Clip;
            });
            Add(m_Sources);

            m_Clip = new ObjectField(UiText.Get("ui.target.clip"))
            {
                objectType = typeof(AnimationClip),
                allowSceneObjects = false,
                tooltip = UiText.Get("ui.target.clip.tooltip"),
            };
            m_Clip.RegisterValueChangedCallback(_ => OnClipChanged());
            Add(m_Clip);

            // 主ボタン 2: クリップを開く
            m_Open = PrimaryButton(OpenClip, "ui.target.open");
            m_Open.name = OpenButtonName;
            m_Open.style.marginTop = 4;
            Add(m_Open);

            // 詳細設定（既定で閉じる）
            m_Advanced = new Foldout { text = UiText.Get("ui.target.advanced"), value = false, name = AdvancedName };
            m_Advanced.style.marginTop = 12;
            var modeChoices = new List<string>();
            foreach (var m in s_Modes) modeChoices.Add(UiText.Get("ui.target.mode." + m));
            m_Mode = new DropdownField(UiText.Get("ui.target.mode"), modeChoices, 0) { tooltip = UiText.Get("ui.target.mode.tooltip") };
            m_Mode.RegisterValueChangedCallback(_ => Refresh());
            m_Advanced.Add(m_Mode);
            m_DerivedPath = new TextField(UiText.Get("ui.target.derivedPath")) { tooltip = UiText.Get("ui.target.derivedPath.tooltip") };
            m_DerivedPath.RegisterValueChangedCallback(_ => m_DerivedPathEdited = true);
            m_Advanced.Add(m_DerivedPath);
            m_NewPath = new TextField(UiText.Get("ui.target.newPath")) { tooltip = UiText.Get("ui.target.newPath.tooltip") };
            m_NewPath.RegisterValueChangedCallback(_ =>
            {
                m_NewPathEdited = true;
                Refresh();
            });
            m_Advanced.Add(m_NewPath);
            Add(m_Advanced);

            // 開始前の検査
            var checks = new Label(UiText.Get("ui.target.checks"));
            checks.style.unityFontStyleAndWeight = FontStyle.Bold;
            checks.style.marginTop = 12;
            Add(checks);
            m_Issues = new VisualElement();
            m_Issues.style.marginTop = 2;
            m_Issues.style.marginBottom = 6;
            Add(m_Issues);

            // Hierarchy の選択からアバターを入れる（開いたときと、選択が変わったとき）。
            // パネルに付く前は変更のイベントが届かないので、値は SetValueWithoutNotify で入れて自分で更新する
            if (!AdoptSelection()) OnAvatarChanged();
            RegisterCallback<AttachToPanelEvent>(_ => Selection.selectionChanged += OnSelectionChanged);
            RegisterCallback<DetachFromPanelEvent>(_ => Selection.selectionChanged -= OnSelectionChanged);
        }

        /// <summary>アバター（アバターのルートに直す）。</summary>
        public GameObject Avatar
        {
            get => m_Avatar.value as GameObject;
            set
            {
                m_AvatarAutoFilled = false;
                m_Avatar.SetValueWithoutNotify(SessionService.ResolveAvatarRoot(value));
                OnAvatarChanged();
            }
        }

        /// <summary>既存のクリップ。</summary>
        public AnimationClip Clip
        {
            get => m_Clip.value as AnimationClip;
            set
            {
                m_Clip.SetValueWithoutNotify(value);
                OnClipChanged();
            }
        }

        /// <summary>新しいクリップの保存先（詳細設定の値。空なら自動）。</summary>
        public string NewClipTargetPath => NewClipPath();

        /// <summary>既存のクリップの編集のしかた（詳細設定の値。直接か派生）。NewClip を入れても変わらない。</summary>
        public EditTargetMode Mode
        {
            get => m_Mode.index >= 0 && m_Mode.index < s_Modes.Length ? s_Modes[m_Mode.index] : EditTargetMode.Direct;
            set
            {
                int i = Array.IndexOf(s_Modes, value);
                if (i < 0) return;
                m_Mode.SetValueWithoutNotify(m_Mode.choices[i]);
                Refresh();
            }
        }

        /// <summary>既存のクリップを開くときに実際に使う編集のしかた（書き込めなければ派生）。</summary>
        public EditTargetMode EffectiveOpenMode
        {
            get
            {
                bool writable = Clip == null || ClipWriter.IsWritable(Clip, out _);
                return StartScreenRules.ResolveOpenMode(Mode, writable);
            }
        }

        private static Button PrimaryButton(Action onClick, string key)
        {
            var b = new Button(onClick) { text = UiText.Get(key) };
            b.style.height = 30;
            b.style.backgroundColor = UiColors.Accent;
            b.style.color = Color.white;
            b.style.unityFontStyleAndWeight = FontStyle.Bold;
            return b;
        }

        private void OnSelectionChanged() => AdoptSelection();

        /// <summary>Hierarchy の選択のアバターを入れる（入れたら true）。</summary>
        private bool AdoptSelection()
        {
            var candidate = Selection.activeGameObject != null ? SessionService.ResolveAvatarRoot(Selection.activeGameObject) : null;
            if (candidate == null || candidate == Avatar) return false;
            if (!StartScreenRules.ShouldAdoptSelection(Avatar != null, m_AvatarAutoFilled, true)) return false;
            m_Avatar.SetValueWithoutNotify(candidate);
            m_AvatarAutoFilled = true;
            OnAvatarChanged();
            return true;
        }

        private void OnClipChanged()
        {
            if (!m_DerivedPathEdited) m_DerivedPath.SetValueWithoutNotify(DefaultDerivedPath());
            Refresh();
        }

        private void OnAvatarChanged()
        {
            m_AvatarHint.style.display = Avatar == null ? DisplayStyle.Flex : DisplayStyle.None;
            if (!m_NewPathEdited) m_NewPath.SetValueWithoutNotify(StartScreenRules.NewClipPath(Avatar != null ? Avatar.name : null));
            UpdateSources();
            Refresh();
        }

        private string DefaultDerivedPath() => Clip != null ? SessionService.DefaultDerivedPath(Clip) : string.Empty;

        private string NewClipPath() =>
            string.IsNullOrEmpty(m_NewPath.value) ? StartScreenRules.NewClipPath(Avatar != null ? Avatar.name : null) : m_NewPath.value;

        private void UpdateSources()
        {
            m_ClipSources = Avatar != null ? SessionService.GetClipSources(Avatar) : new List<ClipSource>();
            var labels = new List<string>();
            foreach (var s in m_ClipSources) labels.Add(string.IsNullOrEmpty(s.LayerName) ? s.Label : s.LayerName + " / " + s.Label);
            m_Sources.choices = labels;
            m_Sources.SetValueWithoutNotify(string.Empty);
            m_Sources.style.display = labels.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>検査、ボタンの有効 / 無効、ツールチップ、派生の保存先の表示を更新する。</summary>
        private void Refresh()
        {
            var openMode = EffectiveOpenMode;
            m_DerivedPath.style.display = Mode == EditTargetMode.Derived || openMode == EditTargetMode.Derived ? DisplayStyle.Flex : DisplayStyle.None;
            m_NewClip.tooltip = UiText.Format("ui.target.newClip.tooltip", NewClipPath());
            m_Open.tooltip = UiText.Format("ui.target.open.tooltip", UiText.Get("ui.target.mode." + openMode));

            m_Issues.Clear();
            if (Avatar == null)
            {
                // アバターが無いときはエラーではなくヒントだけ（上の m_AvatarHint）
                m_NewClip.SetEnabled(false);
                m_Open.SetEnabled(false);
                return;
            }

            // クリップを選んでいればそれを開くときの検査、無ければ新しいクリップで始めるときの検査
            bool forOpen = Clip != null;
            bool hasError = false;
            if (forOpen && openMode != Mode) m_Issues.Add(new HelpBox(UiText.Get("ui.target.autoDerived"), HelpBoxMessageType.Info));
            List<ValidationIssue> issues;
            try { issues = SessionService.Inspect(Avatar, forOpen ? Clip : null, forOpen ? openMode : EditTargetMode.NewClip); }
            catch (Exception e)
            {
                issues = new List<ValidationIssue>();
                Debug.LogException(e);
            }
            foreach (var issue in issues)
            {
                var type = issue.Severity == ValidationSeverity.Error ? HelpBoxMessageType.Error
                    : issue.Severity == ValidationSeverity.Warning ? HelpBoxMessageType.Warning : HelpBoxMessageType.Info;
                m_Issues.Add(new HelpBox(issue.Message, type));
                hasError |= issue.IsError;
            }
            if (issues.Count == 0) m_Issues.Add(new Label(UiText.Get("ui.target.issuesNone")));

            // アバターの問題（Animator が無いなど）は両方のボタンに効く。クリップを選んでいるときの検査は「開く」側の結果
            m_Open.SetEnabled(forOpen && !hasError);
            m_NewClip.SetEnabled(!forOpen ? !hasError : !HasAvatarError());
        }

        /// <summary>新しいクリップで始めるときの検査にエラーがあるか（クリップを選んでいるときの「新しいクリップ」ボタン用）。</summary>
        private bool HasAvatarError()
        {
            try
            {
                foreach (var issue in SessionService.Inspect(Avatar, null, EditTargetMode.NewClip))
                    if (issue.IsError) return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            return false;
        }

        private void StartNewClip()
        {
            Start(new SessionStartRequest
            {
                Avatar = Avatar,
                Clip = null,
                Mode = EditTargetMode.NewClip,
                TargetPath = NewClipPath(),
            });
        }

        private void OpenClip()
        {
            if (Clip == null) return;
            var mode = EffectiveOpenMode;
            Start(new SessionStartRequest
            {
                Avatar = Avatar,
                Clip = Clip,
                Mode = mode,
                TargetPath = mode == EditTargetMode.Derived && !string.IsNullOrEmpty(m_DerivedPath.value) ? m_DerivedPath.value : null,
            });
        }

        private void Start(SessionStartRequest request)
        {
            var result = SessionService.Start(request);
            if (!result.Success)
            {
                string message = L10n.Get(result.ErrorKey);
                if (!string.IsNullOrEmpty(result.ErrorDetail)) message += " (" + result.ErrorDetail + ")";
                m_Notify?.Invoke(message);
                Refresh();
            }
        }

        /// <summary>復旧できるジャーナルがあれば、いちばん上に枠で囲んで出す。</summary>
        private void AddRecovery()
        {
            List<string> journals;
            try { journals = SessionService.FindRecoverableJournals(); }
            catch (Exception e)
            {
                Debug.LogException(e);
                return;
            }
            if (journals == null || journals.Count == 0) return;
            var box = new VisualElement { tooltip = UiText.Get("ui.target.recover.tooltip") };
            box.style.marginBottom = 10;
            box.style.paddingLeft = box.style.paddingRight = 6;
            box.style.paddingTop = box.style.paddingBottom = 4;
            box.style.borderLeftWidth = box.style.borderRightWidth = box.style.borderTopWidth = box.style.borderBottomWidth = 1;
            var border = UiColors.WithAlpha(UiColors.Selected, 0.8f);
            box.style.borderLeftColor = box.style.borderRightColor = box.style.borderTopColor = box.style.borderBottomColor = border;
            box.style.borderTopLeftRadius = box.style.borderTopRightRadius = box.style.borderBottomLeftRadius = box.style.borderBottomRightRadius = 4;
            box.Add(new Label(UiText.Get("ui.target.recover")) { style = { unityFontStyleAndWeight = FontStyle.Bold } });
            foreach (var path in journals)
            {
                var row = new VisualElement { style = { flexDirection = FlexDirection.Row } };
                row.Add(new Label(Path.GetFileName(path)) { style = { flexGrow = 1 } });
                string p = path;
                row.Add(new Button(() =>
                {
                    var r = SessionService.Recover(p);
                    if (!r.Success) m_Notify?.Invoke(L10n.Get(r.ErrorKey));
                }) { text = UiText.Get("ui.target.recoverButton"), tooltip = UiText.Get("ui.target.recoverButton.tooltip") });
                box.Add(row);
            }
            Add(box);
        }
    }
}
