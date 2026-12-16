using UnityEditor;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Core.Vrc
{
    /// <summary>IM9（VRC 連携の拡張）のうち Core の文字列（エラーのキー、パラメータの注釈）。</summary>
    [InitializeOnLoad]
    public static class VrcLinkCoreL10n
    {
        static VrcLinkCoreL10n() => RegisterAll();

        /// <summary>登録する（冪等。Features の文字列の登録からも呼ぶ）。</summary>
        public static void RegisterAll()
        {
            void R(string k, string ja, string en) => L10n.Register(k, ja, en);
            R(ControllerAssignment.NoControllerKey, "コントローラーを選んでください", "Select a controller");
            R(ControllerAssignment.NoClipKey, "配置するクリップを指定してください", "Specify the clip to assign");
            R(ControllerAssignment.NoLayerKey, "レイヤーが見つかりません（{0}）", "Layer not found ({0})");
            R(ControllerAssignment.NoStateKey, "差し替えるステートを選んでください", "Select the state to replace");
            R(ControllerAssignment.BlendTreeKey, "ステート「{0}」は BlendTree なので、クリップを差し替えられません", "State \"{0}\" is a blend tree, so its clip cannot be replaced");
            R(ControllerAssignment.ClipNotAssetKey, "クリップ「{0}」はアセットとして保存されていません。保存してから配置してください", "Clip \"{0}\" is not saved as an asset. Save it before assigning");
            R(ControllerAssignment.BackupFailedKey, "コントローラー「{0}」のバックアップに失敗したので、配置を中止しました", "Backing up controller \"{0}\" failed, so the assignment was cancelled");
            R("vrc.param.builtIn", "VRChat 組み込み", "VRChat built-in");
            R("vrc.param.declared", "Expression Parameters に宣言あり", "declared in Expression Parameters");
            R("vrc.param.notDeclared", "Expression Parameters に宣言なし", "not declared in Expression Parameters");
        }
    }
}
