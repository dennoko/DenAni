using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Compat
{
    /// <summary>
    /// オブジェクトの同定（NFR-COMP-04）。永続的な同定には GlobalObjectId を使う。
    /// 実行中だけの軽い識別子（GetInstanceID / EntityId）はここでだけ扱う。
    /// </summary>
    public static class ObjectIdCompat
    {
        /// <summary>GlobalObjectId の文字列表現。null なら空文字。</summary>
        public static string GetGlobalIdString(Object obj)
        {
            if (obj == null) return string.Empty;
            return GlobalObjectId.GetGlobalObjectIdSlow(obj).ToString();
        }

        /// <summary>GlobalObjectId の文字列からオブジェクトを探す。見つからなければ null。</summary>
        public static Object ResolveGlobalId(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (!GlobalObjectId.TryParse(id, out var gid)) return null;
            return GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid);
        }

        /// <summary>GlobalObjectId の文字列が有効な形式か（オブジェクトの存在は問わない）。</summary>
        public static bool IsValidGlobalId(string id) => !string.IsNullOrEmpty(id) && GlobalObjectId.TryParse(id, out _);

        /// <summary>
        /// 実行中だけ有効な識別キー（辞書のキーやログ用）。永続化には使わないこと。
        /// Unity 6.3 以降は EntityId、それより前は GetInstanceID から作る。
        /// </summary>
        public static long GetRuntimeKey(Object obj)
        {
            if (ReferenceEquals(obj, null)) return 0;
#if UNITY_6000_3_OR_NEWER
            return obj.GetEntityId().GetHashCode();
#else
            return obj.GetInstanceID();
#endif
        }
    }
}
