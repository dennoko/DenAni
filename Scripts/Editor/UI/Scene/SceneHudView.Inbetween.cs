using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    public sealed partial class SceneHudView
    {
        // ---------------- 中割り ----------------

        private void BeginInbetween()
        {
            m_InbetweenPointer = true;
            if (m_Inbetween != null || !CanRun) return;
            var result = InbetweenOperation.TryBegin(m_Session, (PoseParts)DenAniUserPrefs.InbetweenParts, out var op);
            if (op == null)
            {
                EditActions.Report(m_Runtime, result);
                return;
            }
            m_Inbetween = op;
            m_SliderFrame = op.Frame;
            SceneDragState.Begin(this, () =>
            {
                // ポインタは押したままなので m_InbetweenPointer は離すまで保つ（残りのドラッグで確定しないように）
                m_Inbetween?.Cancel();
                m_Inbetween = null;
                m_SliderFrame = int.MinValue;
                m_Runtime?.RequestSample();
                RequestRefresh();
            });
        }

        private void OnInbetweenValue(float value)
        {
            m_SliderValue = value;
            m_InbetweenValue.text = Mathf.RoundToInt(value) + "%";
            float t = InbetweenEaseT(value / 100f);
            if (m_Inbetween != null)
            {
                m_Inbetween.Update(t);
                m_Runtime?.RequestSample();
                return;
            }
            if (m_InbetweenPointer || !CanRun) return;
            // キーボードなどポインタ以外の変更はすぐに確定する
            m_SliderFrame = m_Session.Viewport.Time.CurrentFrame;
            EditActions.Report(m_Runtime, InbetweenOperation.Apply(m_Session, t, DenAniUserPrefs.AutoKey, (PoseParts)DenAniUserPrefs.InbetweenParts));
            m_Runtime?.RequestSample();
        }

        private void FinishInbetween()
        {
            m_InbetweenPointer = false;
            var op = m_Inbetween;
            if (op == null) return;
            m_Inbetween = null;
            SceneDragState.End(this);
            if (m_Session != null)
            {
                var result = op.Complete(m_Session, DenAniUserPrefs.AutoKey);
                EditActions.Report(m_Runtime, result);
            }
            else op.Cancel();
            m_Runtime?.RequestSample();
            RequestRefresh();
        }

        private static readonly PoseParts[] s_PartGroups =
        {
            PoseParts.Root | PoseParts.Torso, PoseParts.Arms, PoseParts.Legs, PoseParts.Fingers, PoseParts.Expression, PoseParts.Other,
        };
        private static readonly string[] s_PartKeys = { "torso", "arms", "legs", "fingers", "expression", "other" };

        private static bool HasNonHumanoidTracks(EditSession session)
        {
            foreach (var t in session.Document.Tracks)
                if (!t.Passthrough && t.Channel.Kind == Dennokoworks.DenAni.Model.Channels.ChannelKind.Binding && !t.Channel.Binding.IsActiveToggle) return true;
            return false;
        }

        private void OpenInbetweenPartsMenu()
        {
            var menu = new GenericMenu();
            for (int i = 0; i < s_PartGroups.Length; i++)
            {
                var group = s_PartGroups[i];
                bool on = (DenAniUserPrefs.InbetweenParts & (int)group) != 0;
                menu.AddItem(new GUIContent(SceneUiText.Get("ui.scene.hud.inbetween.part." + s_PartKeys[i])), on, () =>
                {
                    int bits = DenAniUserPrefs.InbetweenParts;
                    bits = on ? bits & ~(int)group : bits | (int)group;
                    if ((bits & (int)PoseParts.All) == 0) return; // 1 つは残す
                    DenAniUserPrefs.InbetweenParts = bits;
                    UpdateInbetweenPartsButton();
                });
            }
            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent(SceneUiText.Get("ui.scene.hud.inbetween.part.all")), DenAniUserPrefs.InbetweenParts == (int)PoseParts.All, () =>
            {
                DenAniUserPrefs.InbetweenParts = (int)PoseParts.All;
                UpdateInbetweenPartsButton();
            });
            menu.DropDown(m_InbetweenParts.worldBound);
        }

        /// <summary>スライダーの位置（0..1）に、選んだ緩急を掛けた中割りの t。「なし」ならそのまま。</summary>
        internal static float InbetweenEaseT(float t)
        {
            int index = DenAniUserPrefs.InbetweenEase;
            if (index <= 0 || index > EasePresets.All.Count) return t;
            return EaseMath.Remap(EasePresets.All[index - 1].Ease, t);
        }

        private void OpenInbetweenEaseMenu()
        {
            var menu = new GenericMenu();
            int current = DenAniUserPrefs.InbetweenEase;
            menu.AddItem(new GUIContent(SceneUiText.Get("ease.preset.none")), current == 0, () => SetInbetweenEase(0));
            for (int i = 0; i < EasePresets.All.Count; i++)
            {
                int index = i + 1;
                menu.AddItem(new GUIContent(SceneUiText.Get("ease.preset." + EasePresets.All[i].Id)), current == index, () => SetInbetweenEase(index));
            }
            menu.DropDown(m_InbetweenEase.worldBound);
        }

        private void SetInbetweenEase(int index)
        {
            DenAniUserPrefs.InbetweenEase = index;
            UpdateInbetweenEaseButton();
        }

        private void UpdateInbetweenEaseButton()
        {
            int index = DenAniUserPrefs.InbetweenEase;
            string name = index <= 0 ? SceneUiText.Get("ease.preset.none") : SceneUiText.Get("ease.preset." + EasePresets.All[index - 1].Id);
            m_InbetweenEase.text = SceneUiText.Get("ui.scene.hud.inbetween.ease") + ": " + name + " ▾";
            m_InbetweenEase.tooltip = SceneUiText.Get("ui.scene.hud.inbetween.ease.tooltip");
        }

        private void UpdateInbetweenPartsButton()
        {
            int bits = DenAniUserPrefs.InbetweenParts;
            bool all = bits == (int)PoseParts.All;
            m_InbetweenParts.text = SceneUiText.Get("ui.scene.hud.inbetween.parts") + (all ? string.Empty : "*") + " ▾";
            m_InbetweenParts.tooltip = SceneUiText.Get("ui.scene.hud.inbetween.parts.tooltip");
        }

        private void CancelInbetween()
        {
            m_InbetweenPointer = false;
            if (m_Inbetween == null) return;
            SceneDragState.End(this);
            m_Inbetween.Cancel();
            m_Inbetween = null;
        }
    }
}
