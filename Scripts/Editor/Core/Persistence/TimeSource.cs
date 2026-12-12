using System;
using UnityEditor;

namespace Dennokoworks.DenAni.Editor.Core.Persistence
{
    /// <summary>時刻の取得元（テストで差し替える）。</summary>
    public interface ITimeSource
    {
        /// <summary>単調増加する秒（エディタの起動からの経過時間）。待機時間の判定に使う。</summary>
        double Now { get; }
        /// <summary>現在の UTC 時刻（ファイル名とメタ情報に使う）。</summary>
        DateTime UtcNow { get; }
    }

    /// <summary>エディタの時刻。</summary>
    public sealed class EditorTimeSource : ITimeSource
    {
        public static readonly EditorTimeSource Instance = new EditorTimeSource();
        public double Now => EditorApplication.timeSinceStartup;
        public DateTime UtcNow => DateTime.UtcNow;
    }

    /// <summary>手で進める時刻（テスト用）。</summary>
    public sealed class ManualTimeSource : ITimeSource
    {
        public ManualTimeSource(double now = 0, DateTime? utcNow = null)
        {
            Now = now;
            UtcNow = utcNow ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        }

        public double Now { get; set; }
        public DateTime UtcNow { get; set; }

        /// <summary>両方の時刻を seconds 進める。</summary>
        public void Advance(double seconds)
        {
            Now += seconds;
            UtcNow = UtcNow.AddSeconds(seconds);
        }
    }
}
