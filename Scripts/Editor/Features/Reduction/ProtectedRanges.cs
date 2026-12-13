using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.Features.Reduction
{
    /// <summary>
    /// 保護範囲（タグ <see cref="RangeMarkerTags.Protected"/> の範囲マーカー。P2-RED-03）の一覧・追加・削除（WP5b の削減パネルが使う）。
    /// 区間ピン留めベイクも同じマーカーを登録する。変更は SetMarkersCommand（1 件の Undo）。
    /// </summary>
    public static class ProtectedRanges
    {
        public const string InvalidRangeKey = "op.invalidRange";
        public const string NotFoundKey = "reduce.protected.notFound";

        /// <summary>保護範囲のマーカー（ドキュメントの順）。</summary>
        public static List<RangeMarker> List(IReadOnlyClipDocument document)
        {
            var result = new List<RangeMarker>();
            if (document == null) return result;
            foreach (var m in document.Markers)
                if (m != null && m.Tag == RangeMarkerTags.Protected) result.Add(m);
            return result;
        }

        /// <summary>保護範囲を足す（秒。trackIds が空なら全トラック）。</summary>
        public static FeatureOperationResult Add(IReadOnlyClipDocument document, float startTime, float endTime, IEnumerable<TrackId> trackIds = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (float.IsNaN(startTime) || float.IsNaN(endTime) || endTime < startTime || startTime < 0f)
                return FeatureOperationResult.Error(InvalidRangeKey);
            var marker = new RangeMarker(Guid.NewGuid().ToString("N"), startTime, endTime, RangeMarkerTags.Protected, trackIds);
            return FeatureOperationResult.Ok(SetMarkersCommand.AddMarker(document, marker));
        }

        /// <summary>ID のマーカーを外す。</summary>
        public static FeatureOperationResult Remove(IReadOnlyClipDocument document, string markerId)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var after = new List<RangeMarker>();
            bool found = false;
            foreach (var m in document.Markers)
            {
                if (m != null && m.Id == markerId) { found = true; continue; }
                after.Add(m);
            }
            return found ? FeatureOperationResult.Ok(SetMarkersCommand.Create(document, after)) : FeatureOperationResult.Error(NotFoundKey, markerId);
        }
    }
}
