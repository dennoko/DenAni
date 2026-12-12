using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;

namespace Dennokoworks.DenAni.Model.Compilation
{
    /// <summary>
    /// 焼き込みのフェーズ。大きな順序を固定する。新しいステージはいずれかのフェーズに属さなければならない。
    /// </summary>
    public enum BakePhase
    {
        /// <summary>ドキュメントのトラックを作業用の集合へ写す。</summary>
        Source = 0,
        /// <summary>仮想トラックを標準のチャンネルへ焼き込む（P3 MMD リグ）。</summary>
        VirtualRig = 100,
        /// <summary>レイヤーを 1 本にする（P2）。</summary>
        LayerFlatten = 200,
        /// <summary>確定したチャンネルから派生チャンネル（IK ゴール）を作る（P2 FootIk）。</summary>
        Derived = 300,
        /// <summary>出力の正規化（ease → エルミート、連続化、Constant の強制）。</summary>
        Finalize = 400,
    }

    /// <summary>コンパイルの用途。</summary>
    public enum CompileMode
    {
        Preview = 0,
        Save = 1,
        Export = 2,
    }

    /// <summary>
    /// DocumentCompiler の 1 段。入力のチャンネル集合（前の段の出力）を変換して出力する。
    /// <para>
    /// 差分コンパイルでは、まず <see cref="MapDirty"/> で「入力が変わったチャンネル」から「出力を作り直すチャンネル」を求め、
    /// それらのチャンネルについてだけ <see cref="Execute"/> を呼ぶ。Execute の時点で CompileState には、
    /// 作り直すチャンネルは前の段の出力（入力の値）が、それ以外はこの段の前回の出力が入っている。
    /// MapDirty は保守的に（迷ったら広めに）印を付けること。
    /// </para>
    /// 同じフェーズ内の順序は <see cref="OrderInPhase"/> で決め、重複してはならない（アーキテクチャテストで検査する）。
    /// 状態を持たず、同じ入力に対して同じ出力を返すこと（RunsIn(Preview) が false のものを除き、モードによって結果を変えない）。
    /// </summary>
    public interface IBakeStage
    {
        BakePhase Phase { get; }

        /// <summary>同じフェーズの中だけで使う順序（小さいほど先）。</summary>
        int OrderInPhase { get; }

        /// <summary>このモードで実行するか（例: FootIk は Save / Export だけ）。</summary>
        bool RunsIn(CompileMode mode);

        /// <summary>入力が変わったチャンネル dirtyIn から、出力を作り直すチャンネルを dirtyOut に加える。</summary>
        void MapDirty(CompileState state, ISet<ChannelId> dirtyIn, ISet<ChannelId> dirtyOut);

        /// <summary>dirty のチャンネルの出力を作り直す（state を変更する）。</summary>
        void Execute(CompileState state, IReadOnlyCollection<ChannelId> dirty);
    }
}
