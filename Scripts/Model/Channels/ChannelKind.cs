namespace Dennokoworks.DenAni.Model.Channels
{
    /// <summary>チャンネルの種類。</summary>
    public enum ChannelKind : byte
    {
        /// <summary>無効（default の ChannelId）。</summary>
        None = 0,
        /// <summary>Humanoid の Muscle。Index は HumanTrait のインデックス（0..94）。</summary>
        Muscle = 1,
        /// <summary>RootT / RootQ。Index は <see cref="PoseComponent"/>（0..6）。</summary>
        Root = 2,
        /// <summary>IK ゴール。Index は goal * 7 + component。</summary>
        IkGoal = 3,
        /// <summary>パスと型とプロパティで指定する一般のバインディング。</summary>
        Binding = 4,
    }

    /// <summary>位置と回転の成分（RootT/Q、IK ゴールの T/Q）。値は ChannelId.Index に使う。</summary>
    public enum PoseComponent
    {
        TX = 0,
        TY = 1,
        TZ = 2,
        QX = 3,
        QY = 4,
        QZ = 5,
        QW = 6,
    }
}
