using System.Runtime.CompilerServices;

// History の内部操作（CommandBus 専用）をテストから検証するため。
[assembly: InternalsVisibleTo("Dennokoworks.DenAni.Tests.Editor")]

namespace Dennokoworks.DenAni.Model
{
    /// <summary>DenAni 全体の情報（ジャーナルの appVersion などに使う）。</summary>
    public static class DenAniInfo
    {
        /// <summary>DenAni のバージョン文字列。</summary>
        public const string Version = "0.1.0";
    }
}
