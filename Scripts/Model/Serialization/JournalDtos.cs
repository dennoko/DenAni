using System;
using System.Collections.Generic;

namespace Dennokoworks.DenAni.Model.Serialization
{
    // 復旧ジャーナルの DTO（ARCHITECTURE.md §12.2）。ディスクに書く形式で、コードの型から切り離す。
    // フィールド名は JSON のキーになるので、変えるときは schemaVersion を上げて IJournalMigrator を用意する。

    /// <summary>復旧ジャーナル全体。</summary>
    [Serializable]
    public sealed class RecoveryJournalDto
    {
        /// <summary>現在のスキーマのバージョン。</summary>
        /// <remarks>
        /// 2: KeyEase が評価とコンパイルに使われる（EaseKind.Hold を追加）。スキーマ 1 の ease は評価に使われていなかったので、
        /// 1 → 2 の移行で捨てる（<see cref="JournalSerializer.BuiltInMigrators"/>）。
        /// </remarks>
        public const int CurrentSchemaVersion = 2;

        public int schemaVersion = CurrentSchemaVersion;
        public string appVersion;
        public string unityVersion;
        /// <summary>保存時刻（UTC、ISO 8601 の "o" 形式）。</summary>
        public string savedAtUtc;
        public string sessionId;
        public AvatarRefDto avatar = new AvatarRefDto();
        public DocumentDto document = new DocumentDto();
        /// <summary>仮ポーズ（ChannelOverrideBuffer.Pending）。</summary>
        public List<OverrideDto> pending = new List<OverrideDto>();
        public List<ExtensionDto> extensions = new List<ExtensionDto>();
    }

    /// <summary>スキーマのバージョンだけを読むためのヘッダ。</summary>
    [Serializable]
    public sealed class JournalHeaderDto
    {
        public int schemaVersion = -1;
    }

    /// <summary>アバターの参照。</summary>
    [Serializable]
    public sealed class AvatarRefDto
    {
        /// <summary>GlobalObjectId の文字列表現。</summary>
        public string globalObjectId;
        public string scenePath;
        public string name;
    }

    /// <summary>編集モデル。</summary>
    [Serializable]
    public sealed class DocumentDto
    {
        public string targetGuid;
        public string originGuid;
        public string name;
        public float frameRate;
        public int lengthFrames;
        public int nextTrackId;
        public ClipSettingsDto settings = new ClipSettingsDto();
        public List<TrackDto> tracks = new List<TrackDto>();
        public List<MarkerDto> markers = new List<MarkerDto>();
        public List<EventDto> events = new List<EventDto>();
    }

    /// <summary>トラック。</summary>
    [Serializable]
    public sealed class TrackDto
    {
        public int id;
        /// <summary>ChannelId の安定した文字列表現。</summary>
        public string channel;
        public bool locked;
        public bool passthrough;
        /// <summary>明示的なグループ（空なら自動）。</summary>
        public string group;
        /// <summary>UnityEngine.WrapMode の値。</summary>
        public int preWrap;
        public int postWrap;
        public List<KeyDto> keys = new List<KeyDto>();
    }

    /// <summary>
    /// キー。JSON で表せない float（∞、NaN）は 0 を書き、nonFinite のビットで表す（フィールドごとに 2 ビット:
    /// 0 = 有限、1 = +∞、2 = −∞、3 = NaN。順序は t, v, i, o, iw, ow）。
    /// </summary>
    [Serializable]
    public sealed class KeyDto
    {
        public float t;
        public float v;
        public float i;
        public float o;
        public float iw;
        public float ow;
        public int nonFinite;
        /// <summary>WeightedMode の値。</summary>
        public int wm;
        /// <summary>左右の TangentMode の値。</summary>
        public int lm;
        public int rm;
        public bool broken;
        /// <summary>EaseKind の値と制御点。</summary>
        public int ek;
        public float ex1;
        public float ey1;
        public float ex2;
        public float ey2;
    }

    /// <summary>範囲マーカー。</summary>
    [Serializable]
    public sealed class MarkerDto
    {
        public string id;
        public float start;
        public float end;
        public string tag;
        public List<int> tracks = new List<int>();
    }

    /// <summary>アニメーションイベント（オブジェクト参照の引数は保存しない）。</summary>
    [Serializable]
    public sealed class EventDto
    {
        public float time;
        public string functionName;
        public float floatParameter;
        public int intParameter;
        public string stringParameter;
        public int messageOptions;
    }

    /// <summary>クリップの設定（加算の参照ポーズのクリップは保存しない）。</summary>
    [Serializable]
    public sealed class ClipSettingsDto
    {
        public bool loopTime;
        public bool loopBlend;
        public float cycleOffset;
        public float startTime;
        public float stopTime;
        public float orientationOffsetY;
        public float level;
        public bool keepOriginalOrientation;
        public bool keepOriginalPositionY;
        public bool keepOriginalPositionXZ;
        public bool heightFromFeet;
        public bool mirror;
        public bool loopBlendOrientation;
        public bool loopBlendPositionY;
        public bool loopBlendPositionXZ;
        public bool hasAdditiveReferencePose;
        public float additiveReferencePoseTime;
        public int wrapMode;
        public bool legacy;
    }

    /// <summary>上書き値。</summary>
    [Serializable]
    public sealed class OverrideDto
    {
        public string channel;
        public float value;
    }

    /// <summary>ドキュメント拡張。typeId は [DenAniTypeId] の値。</summary>
    [Serializable]
    public sealed class ExtensionDto
    {
        public string typeId;
        public int version;
        public string json;
    }
}
