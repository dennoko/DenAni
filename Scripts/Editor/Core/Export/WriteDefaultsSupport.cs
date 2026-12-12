using System;
using System.Collections.Generic;
using System.Text;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Export
{
    /// <summary>変更プロパティの 1 項目。</summary>
    public sealed class ChangedProperty
    {
        public ChangedProperty(ChannelId channel, BindingCategory category)
        {
            Channel = channel;
            Category = category;
        }

        public ChannelId Channel { get; }
        public BindingCategory Category { get; }
        public string Path => Channel.Kind == ChannelKind.Binding ? Channel.Binding.Path : string.Empty;
        public string TypeName => Channel.Kind == ChannelKind.Binding ? Channel.Binding.TypeFullName : "UnityEngine.Animator";
        public string PropertyName => Channel.Kind == ChannelKind.Binding ? Channel.Binding.PropertyName : HumanoidChannelNaming.GetHumanoidPropertyName(Channel);
        public override string ToString() => string.IsNullOrEmpty(Path) ? $"{TypeName}.{PropertyName}" : $"{Path} : {TypeName}.{PropertyName}";
    }

    /// <summary>
    /// Write Defaults OFF のための変更プロパティ一覧（P1-VRC-07）。クリップが動かすプロパティを分類ごとにまとめる。
    /// </summary>
    public static class ChangedPropertyList
    {
        /// <summary>compiled が動かすプロパティ（分類 → パス → プロパティの順）。</summary>
        public static List<ChangedProperty> Build(CompiledClip compiled)
        {
            var list = new List<ChangedProperty>();
            if (compiled == null) return list;
            foreach (var ch in compiled.Channels) list.Add(new ChangedProperty(ch, BindingClassifier.Categorize(ch)));
            foreach (var t in compiled.ObjectReferenceTracks)
                list.Add(new ChangedProperty(ChannelId.ForBinding(t.Binding), BindingCategory.ObjectReference));
            list.Sort((a, b) =>
            {
                int c = a.Category.CompareTo(b.Category);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Path, b.Path);
                if (c != 0) return c;
                return a.Channel.CompareTo(b.Channel);
            });
            return list;
        }

        /// <summary>分類ごとにまとめる。</summary>
        public static SortedDictionary<BindingCategory, List<ChangedProperty>> Group(IEnumerable<ChangedProperty> items)
        {
            var result = new SortedDictionary<BindingCategory, List<ChangedProperty>>();
            if (items == null) return result;
            foreach (var i in items)
            {
                if (!result.TryGetValue(i.Category, out var l)) result[i.Category] = l = new List<ChangedProperty>();
                l.Add(i);
            }
            return result;
        }

        /// <summary>テキスト（コピー用）。</summary>
        public static string ToText(CompiledClip compiled)
        {
            var sb = new StringBuilder();
            foreach (var kv in Group(Build(compiled)))
            {
                sb.Append("## ").Append(kv.Key).Append(" (").Append(kv.Value.Count).Append(")\n");
                foreach (var p in kv.Value) sb.Append("- ").Append(p).Append('\n');
            }
            return sb.ToString();
        }
    }

    /// <summary>リセット用クリップの生成の結果。</summary>
    public sealed class ResetClipResult
    {
        /// <summary>作ったクリップ（アセットではない。呼び出し側で保存するか破棄する）。</summary>
        public AnimationClip Clip { get; internal set; }
        /// <summary>初期値で書いたチャンネル。</summary>
        public List<ChannelId> Written { get; } = new List<ChannelId>();
        /// <summary>初期値が分からず書かなかったチャンネル（マテリアルのプロパティなど）。</summary>
        public List<ChannelId> Skipped { get; } = new List<ChannelId>();
    }

    /// <summary>
    /// Write Defaults OFF のためのリセット用クリップ（P1-VRC-08）。クリップが動かす Generic のプロパティを、
    /// セッションの開始時に記録した初期値で 1 フレームのクリップにする。Humanoid のチャンネルは対象外。
    /// 書き込みは一時的な ClipDocument → DocumentCompiler（Export）→ CompiledClipApplier の経路を使う。
    /// </summary>
    public static class ResetClipBuilder
    {
        /// <summary>compiled が動かす Generic のプロパティのリセット用クリップを作る。</summary>
        public static ResetClipResult Build(CompiledClip compiled, InitialValueSnapshot initialValues, string clipName = null)
        {
            if (compiled == null) throw new ArgumentNullException(nameof(compiled));
            if (initialValues == null) throw new ArgumentNullException(nameof(initialValues));
            var result = new ResetClipResult();
            float fps = compiled.FrameRate > 0f ? compiled.FrameRate : ClipDocument.DefaultFrameRate;
            var doc = new ClipDocument(fps, 1) { Name = clipName ?? "Reset" };
            var settings = ClipSettingsData.Default;
            doc.SetSettings(settings);

            foreach (var ch in compiled.Channels)
            {
                if (ch.Kind != ChannelKind.Binding) continue;
                if (compiled.TryGetCurve(ch, out var cc) && cc.IsPassthrough) { result.Skipped.Add(ch); continue; }
                if (!initialValues.TryGetValue(ch.Binding, out float value)) { result.Skipped.Add(ch); continue; }
                var curve = new Curve(new[]
                {
                    new Key(0f, value) { LeftTangentMode = TangentMode.Constant, RightTangentMode = TangentMode.Constant, InTangent = 0f, OutTangent = 0f },
                    new Key(FrameMath.FrameToTime(1, fps), value) { LeftTangentMode = TangentMode.Constant, RightTangentMode = TangentMode.Constant, InTangent = 0f, OutTangent = 0f },
                });
                curve.UpdateAllTangents(includeFree: false);
                doc.AddTrack(ch, curve);
                result.Written.Add(ch);
            }

            var resetCompiled = DocumentCompiler.CreateDefault(doc).Compile(CompileMode.Export);
            var clip = new AnimationClip { name = doc.Name };
            CompiledClipApplier.WriteSubset(clip, resetCompiled, resetCompiled.Channels, includeEvents: false, includeObjectReferences: false);
            result.Clip = clip;
            return result;
        }
    }
}
