using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Localization;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Core.Settings
{
    /// <summary>ユーザー設定の保存先（既定は EditorPrefs。テストではメモリ上の実装に差し替える）。</summary>
    public interface IPrefsStore
    {
        bool HasKey(string key);
        int GetInt(string key, int fallback);
        void SetInt(string key, int value);
        float GetFloat(string key, float fallback);
        void SetFloat(string key, float value);
        bool GetBool(string key, bool fallback);
        void SetBool(string key, bool value);
        void DeleteKey(string key);
    }

    /// <summary>EditorPrefs による保存。</summary>
    public sealed class EditorPrefsStore : IPrefsStore
    {
        public bool HasKey(string key) => EditorPrefs.HasKey(key);
        public int GetInt(string key, int fallback) => EditorPrefs.GetInt(key, fallback);
        public void SetInt(string key, int value) => EditorPrefs.SetInt(key, value);
        public float GetFloat(string key, float fallback) => EditorPrefs.GetFloat(key, fallback);
        public void SetFloat(string key, float value) => EditorPrefs.SetFloat(key, value);
        public bool GetBool(string key, bool fallback) => EditorPrefs.GetBool(key, fallback);
        public void SetBool(string key, bool value) => EditorPrefs.SetBool(key, value);
        public void DeleteKey(string key) => EditorPrefs.DeleteKey(key);
    }

    /// <summary>メモリ上の保存（テスト用）。</summary>
    public sealed class MemoryPrefsStore : IPrefsStore
    {
        private readonly Dictionary<string, object> m_Values = new Dictionary<string, object>(StringComparer.Ordinal);
        public bool HasKey(string key) => m_Values.ContainsKey(key);
        public int GetInt(string key, int fallback) => m_Values.TryGetValue(key, out var v) && v is int i ? i : fallback;
        public void SetInt(string key, int value) => m_Values[key] = value;
        public float GetFloat(string key, float fallback) => m_Values.TryGetValue(key, out var v) && v is float f ? f : fallback;
        public void SetFloat(string key, float value) => m_Values[key] = value;
        public bool GetBool(string key, bool fallback) => m_Values.TryGetValue(key, out var v) && v is bool b ? b : fallback;
        public void SetBool(string key, bool value) => m_Values[key] = value;
        public void DeleteKey(string key) => m_Values.Remove(key);
    }

    /// <summary>言語の設定（Auto は OS の言語に従う）。</summary>
    public enum LanguagePreference
    {
        Auto = 0,
        Japanese = 1,
        English = 2,
    }

    /// <summary>仮ポーズがある状態でフレームを移動したときの挙動（P1-POSE-03）。</summary>
    public enum PendingDiscardBehavior
    {
        /// <summary>破棄してステータスバーに通知する（既定）。</summary>
        Discard = 0,
        /// <summary>確認ダイアログを出す。</summary>
        Confirm = 1,
    }

    /// <summary>
    /// ユーザー単位の設定（P1-CFG-02）。EditorPrefs の Dennokoworks.DenAni.* に保存する。
    /// 値を変えると <see cref="Changed"/> を発行する。言語は <see cref="L10n"/> にも反映する。
    /// </summary>
    public static class DenAniUserPrefs
    {
        public const string KeyPrefix = "Dennokoworks.DenAni.";
        private const string LanguageKey = KeyPrefix + "Language";
        private const string AutoKeyKey = KeyPrefix + "AutoKey";
        private const string AutoSaveKey = KeyPrefix + "AutoSave";
        private const string PendingDiscardKey = KeyPrefix + "PendingDiscard";
        private const string ShowBonesKey = KeyPrefix + "ShowBones";
        private const string OnlyKeyedTracksKey = KeyPrefix + "OnlyKeyedTracks";
        private const string ShowSecondsKey = KeyPrefix + "ShowSeconds";
        private const string DefaultWorkModeKey = KeyPrefix + "DefaultWorkMode";
        private const string ShowIkDetailsKey = KeyPrefix + "ShowIkDetails";
        private const string StepInBlockingKey = KeyPrefix + "StepInBlocking";
        private const string InbetweenPartsKey = KeyPrefix + "InbetweenParts";
        private const string InbetweenEaseKey = KeyPrefix + "InbetweenEase";

        private static IPrefsStore s_Store;

        /// <summary>設定が変わったとき（引数はキー）。</summary>
        public static event Action<string> Changed;

        /// <summary>保存先。テストではメモリ上の実装に差し替えられる（null で既定に戻す）。</summary>
        public static IPrefsStore Store
        {
            get => s_Store ?? (s_Store = new EditorPrefsStore());
            set => s_Store = value;
        }

        /// <summary>言語の設定。</summary>
        public static LanguagePreference Language
        {
            get => (LanguagePreference)Store.GetInt(LanguageKey, (int)LanguagePreference.Auto);
            set
            {
                Store.SetInt(LanguageKey, (int)value);
                ApplyLanguage();
                Changed?.Invoke(LanguageKey);
            }
        }

        /// <summary>オートキー（既定 OFF。D-22）。</summary>
        public static bool AutoKey
        {
            get => Store.GetBool(AutoKeyKey, false);
            set => SetBool(AutoKeyKey, value);
        }

        /// <summary>中割りの対象の部位（<see cref="Operations.PoseParts"/> のビット。IM6。既定は全部）。</summary>
        public static int InbetweenParts
        {
            get
            {
                int v = Store.GetInt(InbetweenPartsKey, (int)Operations.PoseParts.All) & (int)Operations.PoseParts.All;
                return v == 0 ? (int)Operations.PoseParts.All : v;
            }
            set
            {
                Store.SetInt(InbetweenPartsKey, value & (int)Operations.PoseParts.All);
                Changed?.Invoke(InbetweenPartsKey);
            }
        }

        /// <summary>
        /// HUD の中割りの緩急（IM3）。0 = なし（等速）、1 以上 = <see cref="Dennokoworks.DenAni.Model.Document.EasePresets.All"/> の（値 − 1）番目。
        /// </summary>
        public static int InbetweenEase
        {
            get => Math.Max(0, Math.Min(Dennokoworks.DenAni.Model.Document.EasePresets.All.Count, Store.GetInt(InbetweenEaseKey, 0)));
            set
            {
                Store.SetInt(InbetweenEaseKey, value);
                Changed?.Invoke(InbetweenEaseKey);
            }
        }

        /// <summary>自動上書き保存（既定 ON。P1-BAK-06）。</summary>
        public static bool AutoSave
        {
            get => Store.GetBool(AutoSaveKey, true);
            set => SetBool(AutoSaveKey, value);
        }

        /// <summary>仮ポーズの破棄の挙動。</summary>
        public static PendingDiscardBehavior PendingDiscard
        {
            get => (PendingDiscardBehavior)Store.GetInt(PendingDiscardKey, (int)PendingDiscardBehavior.Discard);
            set
            {
                Store.SetInt(PendingDiscardKey, (int)value);
                Changed?.Invoke(PendingDiscardKey);
            }
        }

        /// <summary>Scene ビューにボーンを表示する。</summary>
        public static bool ShowBones
        {
            get => Store.GetBool(ShowBonesKey, true);
            set => SetBool(ShowBonesKey, value);
        }

        /// <summary>
        /// Scene のポーズツールで、詳細のハンドル（肘・膝のポール、注視点、腰の IK）を常に表示する（既定 OFF。OFF でも Alt を押している間は表示する。UI_UX_PLAN.md §4.1）。
        /// </summary>
        public static bool ShowIkDetails
        {
            get => Store.GetBool(ShowIkDetailsKey, false);
            set => SetBool(ShowIkDetailsKey, value);
        }

        /// <summary>「キーのあるトラックのみ」の表示（既定 ON。P1-TL-04）。</summary>
        public static bool OnlyKeyedTracks
        {
            get => Store.GetBool(OnlyKeyedTracksKey, true);
            set => SetBool(OnlyKeyedTracksKey, value);
        }

        /// <summary>ルーラーを秒で表示する（既定はフレーム）。</summary>
        public static bool ShowSeconds
        {
            get => Store.GetBool(ShowSecondsKey, false);
            set => SetBool(ShowSecondsKey, value);
        }

        /// <summary>
        /// 新しいセッションの作業モード（既定はブロッキング。UI_UX_PLAN.md §4.5）。開いているセッションのモードは変えない。
        /// </summary>
        public static WorkMode DefaultWorkMode
        {
            get
            {
                int v = Store.GetInt(DefaultWorkModeKey, (int)WorkMode.Blocking);
                return v == (int)WorkMode.Refine ? WorkMode.Refine : WorkMode.Blocking;
            }
            set
            {
                Store.SetInt(DefaultWorkModeKey, (int)value);
                Changed?.Invoke(DefaultWorkModeKey);
            }
        }

        /// <summary>
        /// ブロッキングでキーの間を補間せず前のキーのまま表示する（階段表示）。既定 false（ブロッキングでも補間して動きを確認できる）。
        /// 新しいセッションの初期値になり、ツールバーや HUD で切り替えると、ここにも覚える。
        /// </summary>
        public static bool StepInBlocking
        {
            get => Store.GetBool(StepInBlockingKey, false);
            set => SetBool(StepInBlockingKey, value);
        }

        /// <summary>言語の設定から実際の言語を決める。</summary>
        public static DenAniLanguage ResolveLanguage(LanguagePreference preference)
        {
            switch (preference)
            {
                case LanguagePreference.Japanese: return DenAniLanguage.Japanese;
                case LanguagePreference.English: return DenAniLanguage.English;
                default: return L10n.DefaultLanguage();
            }
        }

        /// <summary>保存されている言語を L10n に反映する。</summary>
        public static void ApplyLanguage() => L10n.Current = ResolveLanguage(Language);

        private static void SetBool(string key, bool value)
        {
            Store.SetBool(key, value);
            Changed?.Invoke(key);
        }
    }
}
