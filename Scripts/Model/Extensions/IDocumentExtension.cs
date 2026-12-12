using System;

namespace Dennokoworks.DenAni.Model.Extensions
{
    /// <summary>
    /// 後続フェーズに固有のドキュメントデータ（P2 のレイヤー、P3 の MMD 仮想リグなど）。
    /// 各機能のアセンブリで定義し、ClipDocument.Extensions に [SerializeReference] で格納する。Model は具体型を知らない。
    /// 実装には <see cref="DenAniTypeIdAttribute"/> を付け、TypeId はその値と同じにする（アーキテクチャテストで検査する）。
    /// 変更はコマンド経由で行う（IDocumentMutationContext.GetExtension で取得する）。
    /// </summary>
    public interface IDocumentExtension
    {
        /// <summary>[DenAniTypeId] と同じ値。CLR の型名に依存しない。</summary>
        string TypeId { get; }

        /// <summary>このデータのスキーマのバージョン（ジャーナルに記録する）。</summary>
        int SchemaVersion { get; }

        /// <summary>ジャーナル用の JSON を返す。</summary>
        string ToJson();

        /// <summary>深いコピーを返す（コマンドの前後状態の保存に使う）。</summary>
        IDocumentExtension CloneDeep();
    }

    /// <summary>
    /// ジャーナルから復元するための任意のインターフェース。
    /// 実装しない拡張は、引数なしのコンストラクタで作ったインスタンスに JsonUtility.FromJsonOverwrite で復元する。
    /// </summary>
    public interface IRestorableDocumentExtension : IDocumentExtension
    {
        /// <summary>JSON から状態を復元する。schemaVersion は書き込んだときのバージョン。古ければ移行すること。</summary>
        void RestoreFromJson(string json, int schemaVersion);
    }

    /// <summary>ドキュメント拡張とステージなどの、安定した型 ID。CLR の型名を変えても変わらない。</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = false)]
    public sealed class DenAniTypeIdAttribute : Attribute
    {
        public DenAniTypeIdAttribute(string id)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("Type id must not be empty.", nameof(id));
            Id = id;
        }

        public string Id { get; }

        /// <summary>型に付いた ID を返す。無ければ null。</summary>
        public static string GetTypeId(Type type)
        {
            if (type == null) return null;
            var attrs = type.GetCustomAttributes(typeof(DenAniTypeIdAttribute), false);
            return attrs.Length > 0 ? ((DenAniTypeIdAttribute)attrs[0]).Id : null;
        }
    }

    /// <summary>
    /// TypeCache による自動登録の対象であることを示す（パネル、ステージ、検査器などの拡張の実装クラスに付ける）。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
    public sealed class DenAniExtensionAttribute : Attribute
    {
        public DenAniExtensionAttribute() { }

        public DenAniExtensionAttribute(string id) { Id = id; }

        /// <summary>任意の ID（デバッグ用の「拡張一覧」に表示する）。</summary>
        public string Id { get; set; }

        /// <summary>同種の拡張の中での並び順。</summary>
        public int Order { get; set; }

        /// <summary>false なら登録しない（一時的な無効化）。</summary>
        public bool Enabled { get; set; } = true;
    }
}
