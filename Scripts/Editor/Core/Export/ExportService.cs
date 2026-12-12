using System;
using System.Collections.Generic;
using System.IO;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Model.Compilation;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Export
{
    /// <summary>書き出しの要求。</summary>
    public sealed class ExportRequest
    {
        /// <summary>書き出す内容（CompileMode.Export でコンパイルしたもの）。</summary>
        public CompiledClip Compiled { get; set; }
        public IExportProfile Profile { get; set; }
        /// <summary>出力先のフォルダ（"Assets/..."）。</summary>
        public string Folder { get; set; }
        /// <summary>出力ファイルの基本名（これにサフィックスを付ける）。</summary>
        public string BaseName { get; set; }
        public ExportOptions Options { get; set; } = new ExportOptions();
        /// <summary>既存のファイルを上書きする（GUID を維持。上書きの前にバックアップする）。null なら設定値。</summary>
        public bool? Overwrite { get; set; }
        /// <summary>上書きしてはいけないアセット（編集対象）のパス。</summary>
        public string ProtectedAssetPath { get; set; }
        public string SessionId { get; set; }
        public BackupService Backup { get; set; }
        /// <summary>検証の文脈（アバターがあれば、対象が見つからないパスなどを検査する）。</summary>
        public GameObject AvatarRoot { get; set; }
    }

    /// <summary>書き出しの結果。</summary>
    public sealed class ExportResult
    {
        public bool Success { get; internal set; }
        public string ErrorKey { get; internal set; }
        public List<ValidationIssue> Issues { get; } = new List<ValidationIssue>();
        /// <summary>書いたアセットのパス。</summary>
        public List<string> WrittenPaths { get; } = new List<string>();
        public List<ExportTarget> Targets { get; } = new List<ExportTarget>();
    }

    /// <summary>
    /// 書き出し（P1-VRC-01〜05）。入力は CompiledClip（Export）で、検査した内容と書き出す内容が一致する。
    /// 書き込みは CompiledClipApplier.WriteSubset（保存と同じ変換）。既存のファイルは GUID を維持して上書きし、前にバックアップする。
    /// </summary>
    public static class ExportService
    {
        /// <summary>登録されている書き出しのプロファイル。</summary>
        public static IReadOnlyList<IExportProfile> Profiles => ExtensionRegistry.GetAll<IExportProfile>();

        /// <summary>ID でプロファイルを探す。</summary>
        public static IExportProfile FindProfile(string id)
        {
            foreach (var p in Profiles)
                if (p.Id == id) return p;
            return null;
        }

        /// <summary>セッションの設定から書き出しの選択肢を作る。</summary>
        public static ExportOptions CreateOptions(AvatarContext avatar, bool? excludeForeign = null)
        {
            var s = DenAniProjectSettings.instance;
            return new ExportOptions
            {
                Avatar = avatar,
                ExcludeForeign = excludeForeign ?? s.ExportAutoExcludeForeign,
                ActionSuffix = s.ActionSuffix,
                FxSuffix = s.FxSuffix,
                GestureSuffix = s.GestureSuffix,
            };
        }

        /// <summary>
        /// 検査だけを行う（プロファイルの検査と、Export 段階の IValidator）。
        /// </summary>
        public static List<ValidationIssue> Validate(ExportRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            var issues = new List<ValidationIssue>();
            if (request.Profile == null || request.Compiled == null) return issues;
            try { issues.AddRange(request.Profile.Validate(request.Compiled, request.Options)); }
            catch (Exception e)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, ValidationRunner.ValidatorFailedCode, "validator.failed", request.Profile.Id, e.Message));
            }
            var ctx = new ValidationContext(ValidationStage.Export)
            {
                AvatarRoot = request.AvatarRoot ?? request.Options?.Avatar?.Root,
                Avatar = request.Options?.Avatar,
                Compiled = request.Compiled,
                ExportProfileId = request.Profile.Id,
            };
            issues.AddRange(ValidationRunner.Run(SessionRuntime.FilterValidators(ValidationStage.Export), ctx));
            return issues;
        }

        /// <summary>出力先のパス（フォルダ / 基本名 + サフィックス.anim）。</summary>
        public static string GetTargetPath(string folder, string baseName, ExportTarget target) =>
            (string.IsNullOrEmpty(folder) ? "Assets" : folder.TrimEnd('/')) + "/" +
            BackupService.SanitizeFileName((string.IsNullOrEmpty(baseName) ? "Clip" : baseName) + (target?.Suffix ?? string.Empty)) + ".anim";

        /// <summary>書き出す。Error があれば何も書かない。</summary>
        public static ExportResult Export(ExportRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            var result = new ExportResult();
            if (request.Profile == null) return Fail(result, "export.noProfile");
            if (request.Compiled == null) return Fail(result, "export.noContent");

            result.Issues.AddRange(Validate(request));
            if (ValidationRunner.HasErrors(result.Issues)) return Fail(result, "export.validationFailed");

            result.Targets.AddRange(request.Profile.Plan(request.Compiled, request.Options));
            bool overwrite = request.Overwrite ?? DenAniProjectSettings.instance.ExportOverwriteExisting;
            var backup = request.Backup ?? new BackupService();

            // 先にすべてのパスを決めて、編集対象を上書きしないことを確かめる
            var paths = new List<string>();
            foreach (var t in result.Targets)
            {
                var path = GetTargetPath(request.Folder, request.BaseName, t);
                if (!string.IsNullOrEmpty(request.ProtectedAssetPath) && string.Equals(path, request.ProtectedAssetPath, StringComparison.OrdinalIgnoreCase))
                    return Fail(result, "export.wouldOverwriteTarget");
                if (!overwrite && AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path) != null) path = AssetDatabase.GenerateUniqueAssetPath(path);
                paths.Add(path);
            }

            for (int i = 0; i < result.Targets.Count; i++)
            {
                var t = result.Targets[i];
                var path = paths[i];
                try
                {
                    var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                    if (existing != null)
                    {
                        backup.Backup(existing, BackupReason.ExportOverwrite, request.SessionId);
                        CompiledClipApplier.WriteSubset(existing, request.Compiled, t.Channels, t.IncludeEvents, t.IncludeObjectReferences);
                        EditorUtility.SetDirty(existing);
                        AssetDatabase.SaveAssetIfDirty(existing);
                    }
                    else
                    {
                        if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path) != null) return Fail(result, "export.pathOccupied");
                        EnsureFolder(Path.GetDirectoryName(path)?.Replace('\\', '/'));
                        var clip = new AnimationClip { name = Path.GetFileNameWithoutExtension(path) };
                        CompiledClipApplier.WriteSubset(clip, request.Compiled, t.Channels, t.IncludeEvents, t.IncludeObjectReferences);
                        AssetDatabase.CreateAsset(clip, path);
                        AssetDatabase.SaveAssetIfDirty(clip);
                    }
                    result.WrittenPaths.Add(path);
                }
                catch (Exception e)
                {
                    result.Issues.Add(new ValidationIssue(ValidationSeverity.Error, "export.writeFailed", "export.writeFailed", path, e.Message));
                    return Fail(result, "export.writeFailed");
                }
            }
            result.Success = true;
            return result;
        }

        /// <summary>セッションの内容を書き出す（Export でコンパイルし、編集対象を保護する）。</summary>
        public static ExportResult ExportSession(EditSession session, IExportProfile profile, string folder, string baseName = null, bool? excludeForeign = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var request = new ExportRequest
            {
                Compiled = session.Compiler.Compile(CompileMode.Export),
                Profile = profile,
                Folder = folder,
                BaseName = baseName ?? (session.TargetClip != null ? session.TargetClip.name : session.Document.Name),
                Options = CreateOptions(session.Avatar, excludeForeign),
                ProtectedAssetPath = session.TargetAssetPath,
                SessionId = session.SessionId,
                AvatarRoot = session.Avatar?.Root,
            };
            return Export(request);
        }

        internal static void EnsureFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;
            var parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        private static ExportResult Fail(ExportResult result, string key)
        {
            result.Success = false;
            result.ErrorKey = key;
            return result;
        }
    }
}
