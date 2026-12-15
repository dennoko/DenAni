using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Extensibility
{
    /// <summary>パネルの置き場所（ARCHITECTURE.md §11.1）。</summary>
    public enum PanelPlacement
    {
        /// <summary>右側のタブ。</summary>
        Right = 0,
        /// <summary>タイムラインの下（予約。今は Right と同じ場所に出す）。</summary>
        Bottom = 1,
    }

    /// <summary>
    /// ツールバーの区画。拡張の項目は、どちらの区画も右寄せの領域の「保存」の前（⋮ メニューの左側）に、Left → Right の順で並ぶ
    /// （UI_UX_PLAN.md §4.7。左側は標準の状態とコマンドに使う）。
    /// </summary>
    public enum ToolbarSection
    {
        /// <summary>拡張の項目の前半（オニオンスキンなどの表示のトグル）。</summary>
        Left = 0,
        /// <summary>拡張の項目の後半。</summary>
        Right = 1,
    }

    /// <summary>
    /// 右パネルのグループ（UI_UX_PLAN.md §4.7、§8）。上段のセグメントでグループを選び、下段にそのグループのタブを出す。
    /// </summary>
    public enum PanelCategory
    {
        /// <summary>作る（ポーズ、IK、表情）。</summary>
        Create = 0,
        /// <summary>整える（削減、レイヤー、オニオンスキン、Foot IK、全身 IK）。<see cref="IPanelCategory"/> を実装していないパネルはこれ。</summary>
        Refine = 1,
        /// <summary>出力（検査、書き出し、再生確認）。R3 で「仕上げ」から改名（作業モードの「仕上げ」と区別するため）。</summary>
        Output = 2,
        /// <summary>その他（履歴、バックアップ）。タブには出さず、ツールバーの ⋮ メニューから開く。</summary>
        Utility = 3,
    }

    /// <summary>
    /// パネルのグループ（任意で実装する。<see cref="IPanelProvider"/> と一緒に実装する）。
    /// 実装していないパネルは <see cref="PanelCategory.Refine"/> として扱う（既存の拡張を壊さないため）。
    /// </summary>
    public interface IPanelCategory
    {
        PanelCategory Category { get; }
    }

    /// <summary>
    /// ほかのパネルのタブの中に並べるパネル（任意で実装する）。HostPanelId のパネルが同じグループで使えるときは、
    /// そのタブの中で、ホストの下に見出し付きで縦に並べる（例: VRC チェックを「検査」タブの中に出す）。
    /// ホストが使えないときは、自分のタブとして出す。
    /// </summary>
    public interface IEmbeddedPanel
    {
        string HostPanelId { get; }
    }

    /// <summary>
    /// パネル（拡張ポイント。ARCHITECTURE.md §11.1）。実装に <c>[DenAniExtension("id", Order = n)]</c> を付け、
    /// 引数なしのコンストラクタを用意すると、TypeCache で見つかってウィンドウのタブに並ぶ（Order の順）。
    /// パネルはドキュメントを直接変更できない。変更は <see cref="PanelContext"/> のコマンド・オペレーション・上書きバッファを通す。
    /// </summary>
    public interface IPanelProvider
    {
        /// <summary>一意の ID（"denani.pose" など）。</summary>
        string Id { get; }
        /// <summary>タブの表示名のローカライズキー。</summary>
        string TitleKey { get; }
        PanelPlacement Placement { get; }
        /// <summary>並び順（小さいほど先）。</summary>
        int Order { get; }
        /// <summary>このセッションで使えるか（例: Humanoid でなければポーズのパネルは出さない）。</summary>
        bool IsAvailable(EditSession session);
        /// <summary>
        /// パネルの中身を作る。セッションが変わる、言語が変わる、タブを切り替えると作り直す。
        /// 後始末は <see cref="PanelContext.RegisterCleanup"/>、表示の更新は <see cref="PanelContext.Changed"/> で受ける。
        /// </summary>
        VisualElement Create(PanelContext context);
    }

    /// <summary>ツールバーの項目（拡張ポイント）。</summary>
    public interface IToolbarItemProvider
    {
        string Id { get; }
        ToolbarSection Section { get; }
        int Order { get; }
        /// <summary>項目を作る（セッションが無いときは context.Session が null）。</summary>
        VisualElement Create(PanelContext context);
    }

    /// <summary>
    /// Scene ビューのツール（拡張ポイント。ARCHITECTURE.md §11.4）。Scene ビューの「DenAni」オーバーレイで切り替える。
    /// 同時に有効なツールは 1 つ。セッションが Active のときだけ OnSceneGUI が呼ばれる。
    /// </summary>
    public interface ISceneTool
    {
        string Id { get; }
        /// <summary>ボタンの表示名のローカライズキー。</summary>
        string TitleKey { get; }
        int Order { get; }
        /// <summary>ツールが選ばれたとき。</summary>
        void OnActivate(ToolContext context);
        /// <summary>Scene ビューの描画と入力（SceneView.duringSceneGui から）。</summary>
        void OnSceneGUI(ToolContext context);
        /// <summary>ほかのツールに切り替わったとき、セッションが終わったとき。ドラッグ中なら取り消すこと。</summary>
        void OnDeactivate();
    }

    /// <summary>Scene ビューの補助描画（拡張ポイント。オニオンスキン、重心など）。ツールの後に、Order の順で描く。</summary>
    public interface ISceneOverlay
    {
        string Id { get; }
        int Order { get; }
        /// <summary>描くか（設定で切り替える）。</summary>
        bool Enabled { get; }
        void Draw(SceneOverlayContext context);
    }

    /// <summary>トラック行の表示（拡張ポイント。仮想リグやカメラのトラック）。</summary>
    public interface ITrackPresenter
    {
        /// <summary>このトラックの表示を受け持つか。group は所属する自動・ユーザー定義のグループ（無ければ null）。</summary>
        bool CanPresent(IReadOnlyTrack track, TrackGroup group);
        /// <summary>行の表示。</summary>
        TrackRowStyle GetStyle(IReadOnlyTrack track, TrackGroup group);
    }

    /// <summary>トラック行の表示の上書き。</summary>
    public sealed class TrackRowStyle
    {
        /// <summary>表示名（null なら既定）。</summary>
        public string DisplayName { get; set; }
        /// <summary>行の名前の色（null なら既定）。</summary>
        public Color? LabelColor { get; set; }
        /// <summary>キーの色（null なら既定）。</summary>
        public Color? KeyColor { get; set; }
        /// <summary>ツールチップ。</summary>
        public string Tooltip { get; set; }
        /// <summary>グループの見出しの名前（null なら既定のグループ分け）。同じ値の行は 1 つのグループにまとめる。</summary>
        public string GroupName { get; set; }
    }
}
