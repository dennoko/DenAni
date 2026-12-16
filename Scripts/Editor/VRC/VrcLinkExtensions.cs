using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Vrc;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace Dennokoworks.DenAni.Editor.Vrc
{
    // IM9: コントローラーへの配置と Expression Parameters の表示のうち、VRC SDK に依存する部分（候補の列挙だけ）。
    // 配置そのもの（Core の ControllerAssignment）と、パラメータの集計（ParameterUsageFinder）は SDK なしで動く。

    /// <summary>VRCAvatarDescriptor の Playable Layers（Base と Special）のコントローラーを、割り当て先の候補にする。</summary>
    [DenAniExtension("vrc.playableLayerControllers", Order = 0)]
    public sealed class VrcControllerCandidateProvider : IControllerCandidateProvider
    {
        public int Priority => 100;

        public IEnumerable<ControllerCandidate> GetControllers(GameObject avatarRoot)
        {
            var d = avatarRoot != null ? avatarRoot.GetComponent<VRCAvatarDescriptor>() : null;
            if (d == null) yield break;
            foreach (var layer in VrcClipSourceProvider.EnumerateLayers(d))
            {
                if (layer.isDefault || !(layer.animatorController is AnimatorController ac)) continue;
                yield return new ControllerCandidate(ac, layer.type + ": " + ac.name, layer.type.ToString());
            }
        }
    }

    /// <summary>VRCAvatarDescriptor の Expression Parameters の宣言を返す。</summary>
    [DenAniExtension("vrc.expressionParameters", Order = 0)]
    public sealed class VrcExpressionParametersProvider : IExpressionParametersProvider
    {
        public IEnumerable<ExpressionParameterInfo> GetParameters(GameObject avatarRoot)
        {
            var d = avatarRoot != null ? avatarRoot.GetComponent<VRCAvatarDescriptor>() : null;
            var asset = d != null ? d.expressionParameters : null;
            if (asset == null || asset.parameters == null) yield break;
            foreach (var p in asset.parameters)
            {
                if (p == null || string.IsNullOrEmpty(p.name)) continue;
                yield return new ExpressionParameterInfo(p.name, p.valueType.ToString(), p.saved, p.networkSynced, p.defaultValue);
            }
        }
    }
}
