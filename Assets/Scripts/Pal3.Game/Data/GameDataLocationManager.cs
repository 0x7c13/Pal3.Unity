// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Data
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Constants;
    using Core.Contract.Constants;
    using Core.DataReader.Cpk;
    using Core.FileSystem;
    using Engine.Logging;
    using Settings;
    using State;

    /// <summary>
    /// Coordinates validation, versioned controlled copying, recovery, pruning,
    /// and user-facing descriptions for game data directory overrides.
    /// Never modifies or deletes user-selected source directories, active open readers,
    /// unrecognized user files, symlinked roots, Saves, or the other game variant.
    /// </summary>
    internal static class GameDataLocationManager
    {
        internal const string ManagedOverridesFolderName = "ManagedGameData";
        internal const string SlotOwnershipMarkerFileName = ".pal3-managed-slot";
        internal const string SlotOwnershipSiblingSuffix = ".managed-owner";
        internal const int MaxCopyDepth = 64;
        internal const int MaxCopyFiles = 16384;
        internal const long MaxSingleFileBytes = 2L * 1024 * 1024 * 1024;
        internal const long MaxTotalBytes = 8L * 1024 * 1024 * 1024;

        private const string OwnershipMarkerHeader = "Pal3.ManagedGameDataSlot/1";
        private const int CopyBufferSize = 64 * 1024;
        private const int GeneratedSlotNameLength = 28; // "v-" (2) + yyyyMMddHHmmssfff (17) + "-" (1) + 8 hex (8)

        private static readonly string[] ImporterSuffixes =
        {
            ".importing",
            ".previous",
            ".import-ready",
            SlotOwnershipSiblingSuffix,
        };

#if PAL3
        private const string CurrentGameDisplayName = "《仙剑奇侠传三》";
        private const string OtherGameDisplayName = "《仙剑奇侠传三外传：问情篇》";
        private const string OtherGameDatabaseVirtualPath = "basedata.cpk\\cbdata\\PAL3A_Softstar.gdb";
#elif PAL3A
        private const string CurrentGameDisplayName = "《仙剑奇侠传三外传：问情篇》";
        private const string OtherGameDisplayName = "《仙剑奇侠传三》";
        private const string OtherGameDatabaseVirtualPath = "basedata.cpk\\cbdata\\PAL3_Softstar.gdb";
#endif

        internal sealed class ManagedImportResult
        {
            internal string InstalledPath
            {
                get;
            }

            internal ICpkFileSystem FileSystem
            {
                get;
            }

            internal ManagedImportResult(string installedPath, ICpkFileSystem fileSystem)
            {
                InstalledPath = installedPath;
                FileSystem = fileSystem;
            }
        }

        internal static string GetManagedOverridesRoot(string persistentDataPath)
        {
            if (string.IsNullOrWhiteSpace(persistentDataPath))
            {
                throw new ArgumentException("Persistent data path is required.", nameof(persistentDataPath));
            }

            return Path.GetFullPath(Path.Combine(persistentDataPath, ManagedOverridesFolderName, GameConstants.AppName));
        }

        internal static bool IsGeneratedSlotName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length != GeneratedSlotNameLength)
            {
                return false;
            }

            if (name[0] != 'v' || name[1] != '-' || name[19] != '-')
            {
                return false;
            }

            for (int i = 2; i < 19; i++)
            {
                if (name[i] < '0' || name[i] > '9')
                {
                    return false;
                }
            }

            for (int i = 20; i < GeneratedSlotNameLength; i++)
            {
                char c = name[i];
                bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!isHex)
                {
                    return false;
                }
            }

            return true;
        }

        internal static bool IsManagedOverridePath(string persistentDataPath, string candidatePath)
        {
            if (string.IsNullOrWhiteSpace(persistentDataPath) || string.IsNullOrWhiteSpace(candidatePath))
            {
                return false;
            }

            return TryGetOwnedManagedSlotFullPath(persistentDataPath, candidatePath, requireOwnershipMarker: true, out _);
        }

        internal static string AllocateVersionedSlotPath(string persistentDataPath, IEnumerable<string> protectedPaths = null)
        {
            string root = EnsureManagedRootIsSafeRealDirectory(persistentDataPath, createIfMissing: true);
            List<string> normalizedProtected = NormalizeProtectedPaths(protectedPaths);

            for (int attempt = 0; attempt < 64; attempt++)
            {
                string stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
                string suffix = Guid.NewGuid().ToString("N").Substring(0, 8);
                string candidate = Path.GetFullPath(Path.Combine(root, $"v-{stamp}-{suffix}"));

                if (Directory.Exists(candidate) || File.Exists(candidate) ||
                    HasAnyImporterArtifact(candidate) ||
                    IsPathProtected(candidate, normalizedProtected))
                {
                    continue;
                }

                return candidate;
            }

            throw new IOException("无法为游戏数据副本分配新的版本目录。");
        }

        internal static ICpkFileSystem ValidateGameDataDirectory(
            string candidatePath,
            Crc32Hash crcHash,
            int codepage,
            Func<string, ICpkFileSystem> validator = null)
        {
            if (string.IsNullOrWhiteSpace(candidatePath))
            {
                throw new DirectoryNotFoundException("未指定游戏数据目录。");
            }

            string fullPath = Path.GetFullPath(candidatePath);
            if (!Directory.Exists(fullPath))
            {
                throw new DirectoryNotFoundException($"游戏数据目录不存在：{fullPath}");
            }

            Func<string, ICpkFileSystem> effectiveValidator = validator ??
                (path => GameResourceInitializer.InitializeImportedCpkFileSystem(path, crcHash, codepage));

            ICpkFileSystem fileSystem = effectiveValidator(fullPath);
            return fileSystem ?? throw new InvalidDataException("游戏数据校验未返回有效文件系统。");
        }

        internal static ManagedImportResult ImportManagedCopy(
            string persistentDataPath,
            IEnumerable<string> protectedPaths,
            Action<string, CancellationToken> copyToStage,
            Func<string, ICpkFileSystem> validator,
            CancellationToken cancellationToken)
        {
            if (copyToStage == null)
            {
                throw new ArgumentNullException(nameof(copyToStage));
            }

            if (validator == null)
            {
                throw new ArgumentNullException(nameof(validator));
            }

            cancellationToken.ThrowIfCancellationRequested();
            string slotPath = AllocateVersionedSlotPath(persistentDataPath, protectedPaths);
            string slotName = Path.GetFileName(slotPath);
            string siblingMarkerPath = slotPath + SlotOwnershipSiblingSuffix;
            WriteOwnershipMarkerFile(siblingMarkerPath, slotName);

            var importer = new ResourceDirectoryImporter(slotPath, validator);
            bool succeeded = false;
            try
            {
                ICpkFileSystem fileSystem = importer.Import((stagePath, token) =>
                {
                    // Stage starts empty for strict copiers such as Android ResourceDirectoryCopier.
                    copyToStage(stagePath, token);
                    token.ThrowIfCancellationRequested();
                    WriteOwnershipMarkerFile(Path.Combine(stagePath, SlotOwnershipMarkerFileName), slotName);
                }, cancellationToken);
                succeeded = true;
                return new ManagedImportResult(GameSettings.NormalizeDirectoryPath(slotPath), fileSystem);
            }
            finally
            {
                if (!succeeded && !Directory.Exists(slotPath) && !HasImporterWorkingArtifacts(slotPath))
                {
                    TryDeleteFileIfNotSymlink(siblingMarkerPath);
                }
            }
        }

        private static bool ShouldAllowAtomicMoveFromNativeStaging(string stagedPath)
        {
            if (string.IsNullOrWhiteSpace(stagedPath))
            {
                return false;
            }

            try
            {
                string stagingRoot = GameSettings.TrimDirectorySeparators(
                    Path.GetFullPath(Path.Combine(Path.GetTempPath(), "PAL3OriginalDocuments")));
                string fullStaged = GameSettings.TrimDirectorySeparators(Path.GetFullPath(stagedPath));
                return fullStaged.StartsWith(stagingRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static ManagedImportResult ImportFromStagedSelection(
            string stagedSourcePath,
            string persistentDataPath,
            IEnumerable<string> protectedPaths,
            Func<string, ICpkFileSystem> validator,
            CancellationToken cancellationToken)
        {
            if (File.Exists(stagedSourcePath) && Path.GetExtension(stagedSourcePath).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return ImportManagedCopy(persistentDataPath, protectedPaths,
                    (stage, token) => GameDataArchive.Extract(stagedSourcePath, stage, token), validator, cancellationToken);
            }

            if (string.IsNullOrWhiteSpace(stagedSourcePath) || !Directory.Exists(stagedSourcePath))
            {
                throw new DirectoryNotFoundException("所选游戏数据临时目录不可用。");
            }

            string normalizedSource = Path.GetFullPath(stagedSourcePath);
            return ImportManagedCopy(
                persistentDataPath,
                protectedPaths,
                (stagePath, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    if (ShouldAllowAtomicMoveFromNativeStaging(normalizedSource) && TryMoveStagedDirectory(normalizedSource, stagePath))
                    {
                        return;
                    }

                    Directory.CreateDirectory(stagePath);
                    CopyDirectorySafely(normalizedSource, stagePath, token);
                },
                validator,
                cancellationToken);
        }

        internal static void CopyDirectorySafely(
            string sourceRoot,
            string destinationRoot,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(sourceRoot) || !Directory.Exists(sourceRoot))
            {
                throw new DirectoryNotFoundException($"源目录不存在：{sourceRoot}");
            }

            string canonicalSource = TrimSeparators(Path.GetFullPath(sourceRoot));
            string canonicalDestination = TrimSeparators(Path.GetFullPath(destinationRoot));
            if (IsSymlinkOrReparsePoint(canonicalSource))
            {
                throw new IOException("不支持将符号链接作为源游戏数据根目录。");
            }

            Directory.CreateDirectory(canonicalDestination);
            int fileCount = 0;
            long totalBytes = 0;
            CopyDirectoryRecursive(
                canonicalSource,
                canonicalSource + Path.DirectorySeparatorChar,
                canonicalDestination,
                canonicalDestination + Path.DirectorySeparatorChar,
                depth: 0,
                ref fileCount,
                ref totalBytes,
                cancellationToken);
        }

        internal static void RecoverManagedSlotIfNeeded(
            string persistentDataPath,
            string preferredPath,
            Func<string, ICpkFileSystem> validator)
        {
            if (validator == null ||
                !TryGetOwnedManagedSlotFullPath(persistentDataPath, preferredPath, requireOwnershipMarker: true, out string slotPath))
            {
                return;
            }

            if (!Directory.Exists(slotPath) && !HasImporterWorkingArtifacts(slotPath))
            {
                return;
            }

            var importer = new ResourceDirectoryImporter(slotPath, validator);
            importer.Recover();
        }

        internal static void PruneUnusedManagedCopies(
            string persistentDataPath,
            IEnumerable<string> protectedPaths)
        {
            if (string.IsNullOrWhiteSpace(persistentDataPath))
            {
                return;
            }

            if (!TryGetExistingSafeManagedRoot(persistentDataPath, out string root))
            {
                return;
            }

            List<string> normalizedProtected = NormalizeProtectedPaths(protectedPaths);
            string rootPrefix = TrimSeparators(root) + Path.DirectorySeparatorChar;
            var candidateSlots = new HashSet<string>(PathComparer);

            foreach (string entry in Directory.EnumerateFileSystemEntries(root))
            {
                string fullEntry = TrimSeparators(Path.GetFullPath(entry));
                if (!fullEntry.StartsWith(rootPrefix, PathComparison) || IsSymlinkOrReparsePoint(fullEntry))
                {
                    continue;
                }

                string entryName = Path.GetFileName(fullEntry);
                string logicalSlotName = StripImporterSuffix(entryName);
                if (!IsGeneratedSlotName(logicalSlotName))
                {
                    // Never touch unrecognized user files or folders inside ManagedGameData/<AppName>.
                    continue;
                }

                candidateSlots.Add(Path.Combine(root, logicalSlotName));
            }

            foreach (string slotPath in candidateSlots)
            {
                string slotName = Path.GetFileName(slotPath);
                if (IsPathProtected(slotPath, normalizedProtected) ||
                    HasAnyProtectedImporterArtifact(slotPath, normalizedProtected))
                {
                    continue;
                }

                if (!IsPositivelyOwnedManagedSlot(slotPath, slotName))
                {
                    // Require positive ownership marker before deleting any slot or staging artifact.
                    continue;
                }

                DeleteOwnedManagedSlotArtifacts(slotPath);
            }
        }

        internal static void ScheduleAbandonedManagedSlotCleanup(
            Task<GameDataFolderImportOutcome> importTask,
            string persistentRoot,
            string[] protectedPaths)
        {
            if (importTask == null)
            {
                return;
            }

            _ = importTask.ContinueWith(completed =>
            {
                if (completed.Status == TaskStatus.RanToCompletion &&
                    !string.IsNullOrEmpty(completed.Result?.InstalledPath))
                {
                    DeleteAbandonedManagedSlot(
                        persistentRoot,
                        completed.Result.InstalledPath,
                        protectedPaths);
                }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        internal static void DeleteAbandonedManagedSlot(
            string persistentDataPath,
            string slotPath,
            IEnumerable<string> protectedPaths)
        {
            if (!TryGetOwnedManagedSlotFullPath(persistentDataPath, slotPath, requireOwnershipMarker: true, out string fullSlot))
            {
                return;
            }

            List<string> normalizedProtected = NormalizeProtectedPaths(protectedPaths);
            if (IsPathProtected(fullSlot, normalizedProtected) ||
                HasAnyProtectedImporterArtifact(fullSlot, normalizedProtected))
            {
                return;
            }

            DeleteOwnedManagedSlotArtifacts(fullSlot);
        }

        internal static string FormatValidationError(string candidatePath, Exception error)
        {
            if (error is OperationCanceledException)
            {
                return "已取消切换游戏数据目录。";
            }

            if (!string.IsNullOrWhiteSpace(candidatePath) &&
                Directory.Exists(candidatePath) &&
                LooksLikeOtherGameDirectory(candidatePath))
            {
                return $"所选目录为{OtherGameDisplayName}的游戏数据，当前应用为{CurrentGameDisplayName}，请选择对应作品的原始游戏数据根目录。";
            }

            return error switch
            {
                DirectoryNotFoundException => "所选目录不存在或无法访问，请重新选择原始游戏数据根目录。",
                FileNotFoundException => $"所选目录缺少{CurrentGameDisplayName}所需的原始游戏数据文件（请确认已选到包含 basedata、music、scene 的根目录）。",
                InvalidDataException or EndOfStreamException => $"所选目录的游戏数据校验未通过，文件可能损坏或不属于{CurrentGameDisplayName}。",
                UnauthorizedAccessException => "没有权限读取所选目录，请检查访问权限后重试。",
                IOException io => $"读取或复制游戏数据失败：{io.Message}",
                _ => $"游戏数据校验失败：{error?.GetBaseException().Message ?? "未知错误"}",
            };
        }

        internal static string DescribeEffectiveLocation(GameSettings settings, string runtimeDataRoot)
        {
            string effective = !string.IsNullOrEmpty(settings?.EffectiveGameDataFolderPath)
                ? settings.EffectiveGameDataFolderPath
                : GameSettings.NormalizeDirectoryPath(runtimeDataRoot);

            if (string.IsNullOrEmpty(effective))
            {
                return "未知";
            }

            string category = ClassifyLocation(settings, effective);
            return $"{category}\n{FormatDisplayPath(settings, effective)}";
        }

        internal static string DescribePendingLocation(GameSettings settings, string runtimeDataRoot)
        {
            if (settings == null)
            {
                return "与当前一致";
            }

            string effective = !string.IsNullOrEmpty(settings.EffectiveGameDataFolderPath)
                ? settings.EffectiveGameDataFolderPath
                : GameSettings.NormalizeDirectoryPath(runtimeDataRoot);

            if (!string.IsNullOrEmpty(settings.PreferredGameDataFolderPath))
            {
                string preferred = settings.PreferredGameDataFolderPath;
                string category = ClassifyLocation(settings, preferred);
                if (!string.IsNullOrEmpty(effective) && settings.AreSameDirectoryPath(preferred, effective))
                {
                    return $"与当前一致（{category}）";
                }

                return $"{category}（重新加载后生效）\n{FormatDisplayPath(settings, preferred)}";
            }

            if (!string.IsNullOrEmpty(settings.GameDataFolderPath))
            {
                string saved = settings.GameDataFolderPath;
                if (!string.IsNullOrEmpty(effective) && settings.AreSameDirectoryPath(saved, effective))
                {
                    return $"与当前一致（{ClassifyLocation(settings, saved)}）";
                }

                return $"{ClassifyLocation(settings, saved)}（重新加载后生效）\n{FormatDisplayPath(settings, saved)}";
            }

            string expectedAuto = settings.GetExpectedAutomaticGameDataFolderPath();
            if (!string.IsNullOrEmpty(expectedAuto))
            {
                string autoCategory = settings.IsEmbeddedGameDataLocation(expectedAuto)
                    ? "内置数据（自动检测）"
                    : "默认数据目录（自动检测）";
                if (!string.IsNullOrEmpty(effective) && settings.AreSameDirectoryPath(expectedAuto, effective))
                {
                    return $"与当前一致（{autoCategory}）";
                }

                return $"{autoCategory}（重新加载后生效）\n{FormatDisplayPath(settings, expectedAuto)}";
            }

            return !string.IsNullOrEmpty(effective) && !settings.IsAutomaticSearchLocation(effective)
                ? "自动检测（重新加载时选择目录）"
                : "自动检测";
        }

        internal static string FormatDisplayPath(GameSettings settings, string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            string trimmed = TrimSeparators(GameSettings.NormalizeDirectoryPath(path));
            if (settings != null && settings.IsEmbeddedGameDataLocation(trimmed))
            {
                return $"StreamingAssets/{GameConstants.AppName}";
            }

            if (settings != null &&
                !string.IsNullOrWhiteSpace(settings.PersistentDataRoot) &&
                TryGetOwnedManagedSlotFullPath(settings.PersistentDataRoot, trimmed, requireOwnershipMarker: false, out string slotPath))
            {
                string slotName = Path.GetFileName(slotPath);
                return $"应用数据副本/{GameConstants.AppName}/{slotName}";
            }

            return trimmed;
        }

        private static string ClassifyLocation(GameSettings settings, string path)
        {
            if (settings == null || string.IsNullOrWhiteSpace(path))
            {
                return "自定义目录";
            }

            if (settings.IsEmbeddedGameDataLocation(path))
            {
                return "内置数据";
            }

            if (!string.IsNullOrWhiteSpace(settings.PersistentDataRoot) &&
                TryGetOwnedManagedSlotFullPath(settings.PersistentDataRoot, path, requireOwnershipMarker: false, out _))
            {
                return "已导入副本";
            }

            if (settings.AreSameDirectoryPath(path, settings.PersistentGameDataFolderPath))
            {
                return "应用默认目录";
            }

            return "自定义目录";
        }

        private static string EnsureManagedRootIsSafeRealDirectory(string persistentDataPath, bool createIfMissing)
        {
            if (string.IsNullOrWhiteSpace(persistentDataPath))
            {
                throw new ArgumentException("Persistent data path is required.", nameof(persistentDataPath));
            }

            string persistentFull = TrimSeparators(Path.GetFullPath(persistentDataPath));
            string managedParent = Path.Combine(persistentFull, ManagedOverridesFolderName);
            string variantRoot = Path.Combine(managedParent, GameConstants.AppName);

            ValidateSafeDirectorySegment(managedParent, createIfMissing);
            ValidateSafeDirectorySegment(variantRoot, createIfMissing);
            return variantRoot;
        }

        private static bool TryGetExistingSafeManagedRoot(string persistentDataPath, out string variantRoot)
        {
            variantRoot = null;
            if (string.IsNullOrWhiteSpace(persistentDataPath))
            {
                return false;
            }

            try
            {
                string persistentFull = TrimSeparators(Path.GetFullPath(persistentDataPath));
                string managedParent = Path.Combine(persistentFull, ManagedOverridesFolderName);
                string candidateVariantRoot = Path.Combine(managedParent, GameConstants.AppName);
                if (!IsExistingNonSymlinkDirectory(managedParent) ||
                    !IsExistingNonSymlinkDirectory(candidateVariantRoot))
                {
                    return false;
                }

                variantRoot = candidateVariantRoot;
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static void ValidateSafeDirectorySegment(string directoryPath, bool createIfMissing)
        {
            if (IsSymlinkOrReparsePoint(directoryPath))
            {
                throw new IOException($"受管游戏数据目录不能是符号链接：{directoryPath}");
            }

            if (File.Exists(directoryPath))
            {
                throw new IOException($"受管游戏数据路径被同名文件占用：{directoryPath}");
            }

            if (Directory.Exists(directoryPath))
            {
                return;
            }

            if (createIfMissing)
            {
                Directory.CreateDirectory(directoryPath);
                if (IsSymlinkOrReparsePoint(directoryPath))
                {
                    throw new IOException($"受管游戏数据目录不能是符号链接：{directoryPath}");
                }
            }
        }

        private static bool IsExistingNonSymlinkDirectory(string path)
        {
            return Directory.Exists(path) && !IsSymlinkOrReparsePoint(path);
        }

        private static void WriteOwnershipMarkerFile(string markerPath, string slotName)
        {
            string expectedContent = BuildOwnershipMarkerContent(slotName);
            File.WriteAllText(markerPath, expectedContent, Encoding.UTF8);
        }

        private static string BuildOwnershipMarkerContent(string slotName) =>
            $"{OwnershipMarkerHeader}\n{GameConstants.AppName}\n{slotName}\n";

        private static bool IsPositivelyOwnedManagedSlot(string slotPath, string slotName)
        {
            if (!IsGeneratedSlotName(slotName) || IsSymlinkOrReparsePoint(slotPath))
            {
                return false;
            }

            string siblingMarker = slotPath + SlotOwnershipSiblingSuffix;
            if (HasExpectedOwnershipMarkerFile(siblingMarker, slotName))
            {
                return true;
            }

            string innerMarker = Path.Combine(slotPath, SlotOwnershipMarkerFileName);
            if (Directory.Exists(slotPath) && HasExpectedOwnershipMarkerFile(innerMarker, slotName))
            {
                return true;
            }

            string stageMarker = Path.Combine(slotPath + ".importing", SlotOwnershipMarkerFileName);
            if (Directory.Exists(slotPath + ".importing") &&
                !IsSymlinkOrReparsePoint(slotPath + ".importing") &&
                HasExpectedOwnershipMarkerFile(stageMarker, slotName))
            {
                return true;
            }

            string previousMarker = Path.Combine(slotPath + ".previous", SlotOwnershipMarkerFileName);
            if (Directory.Exists(slotPath + ".previous") &&
                !IsSymlinkOrReparsePoint(slotPath + ".previous") &&
                HasExpectedOwnershipMarkerFile(previousMarker, slotName))
            {
                return true;
            }

            return false;
        }

        private static bool HasExpectedOwnershipMarkerFile(string markerPath, string slotName)
        {
            try
            {
                if (!File.Exists(markerPath) || IsSymlinkOrReparsePoint(markerPath))
                {
                    return false;
                }

                string content = File.ReadAllText(markerPath, Encoding.UTF8);
                return string.Equals(content, BuildOwnershipMarkerContent(slotName), StringComparison.Ordinal);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static void DeleteOwnedManagedSlotArtifacts(string slotPath)
        {
            TryDeleteEntryIfNotSymlink(slotPath);
            TryDeleteEntryIfNotSymlink(slotPath + ".importing");
            TryDeleteEntryIfNotSymlink(slotPath + ".previous");
            TryDeleteFileIfNotSymlink(slotPath + ".import-ready");
            // Remove sibling ownership marker last so an interrupted deletion remains recognizable on next startup.
            if (!Directory.Exists(slotPath) && !HasImporterWorkingArtifacts(slotPath))
            {
                TryDeleteFileIfNotSymlink(slotPath + SlotOwnershipSiblingSuffix);
            }
        }

        private static bool LooksLikeOtherGameDirectory(string candidatePath)
        {
            try
            {
#if PAL3
                string otherMarker = Path.Combine(candidatePath, "scene", "SCN.CPK");
                string otherMarkerLower = Path.Combine(candidatePath, "scene", "sce.cpk");
                if (File.Exists(otherMarker) || File.Exists(otherMarkerLower))
                {
                    return true;
                }
#elif PAL3A
                string otherMarker = Path.Combine(candidatePath, "scene", "T01.cpk");
                string otherMarkerUpper = Path.Combine(candidatePath, "scene", "Q17.cpk");
                if (File.Exists(otherMarker) || File.Exists(otherMarkerUpper))
                {
                    return true;
                }
#endif
                string baseDataCpk = Path.Combine(candidatePath, FileConstants.BaseDataCpkFileRelativePath);
                if (!File.Exists(baseDataCpk))
                {
                    return false;
                }

                var crc = new Crc32Hash();
                crc.Init();
                var fileSystem = new CpkFileSystem(candidatePath, crc, 936);
                fileSystem.Mount(FileConstants.BaseDataCpkFileRelativePath, 936);
                string expectedDatabase = FileConstants.CombatDataFolderVirtualPath + $"{GameConstants.AppName}_Softstar.gdb";
                return !fileSystem.FileExists(expectedDatabase) && fileSystem.FileExists(OtherGameDatabaseVirtualPath);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryMoveStagedDirectory(string source, string stagePath)
        {
            try
            {
                if (Directory.Exists(stagePath))
                {
                    Directory.Delete(stagePath, recursive: false);
                }

                Directory.Move(source, stagePath);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static void CopyDirectoryRecursive(
            string currentSource,
            string sourceRootPrefix,
            string currentDestination,
            string destinationRootPrefix,
            int depth,
            ref int fileCount,
            ref long totalBytes,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (depth > MaxCopyDepth)
            {
                throw new IOException($"游戏数据目录嵌套层级超过限制（最多 {MaxCopyDepth} 层）。");
            }

            var directoryInfo = new DirectoryInfo(currentSource);
            foreach (FileSystemInfo entry in directoryInfo.EnumerateFileSystemInfos())
            {
                cancellationToken.ThrowIfCancellationRequested();

                string name = entry.Name;
                if (ShouldSkipMetadataEntry(name))
                {
                    continue;
                }

                ValidateEntryName(name);
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    // Never traverse or copy symlinks/junctions out of the selected source.
                    continue;
                }

                string fullSource = TrimSeparators(Path.GetFullPath(entry.FullName));
                if (!fullSource.StartsWith(sourceRootPrefix, PathComparison))
                {
                    throw new IOException("检测到越界源路径，已拒绝复制。");
                }

                string fullDestination = TrimSeparators(Path.GetFullPath(Path.Combine(currentDestination, name)));
                if (!fullDestination.StartsWith(destinationRootPrefix, PathComparison))
                {
                    throw new IOException("检测到越界目标路径，已拒绝复制。");
                }

                if (entry is DirectoryInfo)
                {
                    Directory.CreateDirectory(fullDestination);
                    CopyDirectoryRecursive(
                        fullSource,
                        sourceRootPrefix,
                        fullDestination,
                        destinationRootPrefix,
                        depth + 1,
                        ref fileCount,
                        ref totalBytes,
                        cancellationToken);
                }
                else if (entry is FileInfo file)
                {
                    fileCount++;
                    if (fileCount > MaxCopyFiles)
                    {
                        throw new IOException($"游戏数据文件数量超过上限（最多 {MaxCopyFiles} 个）。");
                    }

                    long length = file.Length;
                    if (length > MaxSingleFileBytes)
                    {
                        throw new IOException($"单个文件体积超过上限：{name}");
                    }

                    CopySingleFile(fullSource, fullDestination, ref totalBytes, cancellationToken);
                }
            }
        }

        private static void CopySingleFile(
            string sourceFile,
            string destinationFile,
            ref long totalBytes,
            CancellationToken cancellationToken)
        {
            byte[] buffer = new byte[CopyBufferSize];
            long copiedForFile = 0;

            using var input = new FileStream(sourceFile, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var output = new FileStream(destinationFile, FileMode.CreateNew, FileAccess.Write, FileShare.None);

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = input.Read(buffer, 0, buffer.Length);
                if (count <= 0)
                {
                    break;
                }

                copiedForFile += count;
                if (copiedForFile > MaxSingleFileBytes)
                {
                    throw new IOException($"单个文件体积超过上限：{Path.GetFileName(sourceFile)}");
                }

                totalBytes += count;
                if (totalBytes > MaxTotalBytes)
                {
                    throw new IOException("所选目录总体积超过上限（8 GiB）。");
                }

                output.Write(buffer, 0, count);
            }

            output.Flush();
        }

        private static bool ShouldSkipMetadataEntry(string name)
        {
            return string.IsNullOrEmpty(name) ||
                   name.StartsWith("._", StringComparison.Ordinal) ||
                   string.Equals(name, "__MACOSX", StringComparison.Ordinal) ||
                   string.Equals(name, ".DS_Store", StringComparison.Ordinal);
        }

        private static void ValidateEntryName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name == "." || name == "..")
            {
                throw new IOException("所选目录包含非法文件名。");
            }

            foreach (char character in name)
            {
                if (character == '/' || character == '\\' || char.IsControl(character))
                {
                    throw new IOException("所选目录包含非法文件名字符。");
                }
            }
        }

        private static bool IsSymlinkOrReparsePoint(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    return false;
                }

                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryGetOwnedManagedSlotFullPath(
            string persistentDataPath,
            string candidatePath,
            bool requireOwnershipMarker,
            out string fullSlot)
        {
            fullSlot = null;
            if (string.IsNullOrWhiteSpace(persistentDataPath) || string.IsNullOrWhiteSpace(candidatePath))
            {
                return false;
            }

            try
            {
                if (!TryGetExistingSafeManagedRoot(persistentDataPath, out string root))
                {
                    return false;
                }

                string candidate = TrimSeparators(Path.GetFullPath(candidatePath));
                string parent = Path.GetDirectoryName(candidate);
                if (string.IsNullOrEmpty(parent))
                {
                    return false;
                }

                if (!string.Equals(TrimSeparators(parent), TrimSeparators(root), PathComparison))
                {
                    return false;
                }

                string slotName = Path.GetFileName(candidate);
                if (!IsGeneratedSlotName(slotName) || IsSymlinkOrReparsePoint(candidate))
                {
                    return false;
                }

                if (requireOwnershipMarker && !IsPositivelyOwnedManagedSlot(candidate, slotName))
                {
                    return false;
                }

                fullSlot = candidate;
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return false;
            }
        }

        private static bool HasAnyImporterArtifact(string slotPath)
        {
            foreach (string suffix in ImporterSuffixes)
            {
                string artifact = slotPath + suffix;
                if (Directory.Exists(artifact) || File.Exists(artifact) || IsSymlinkOrReparsePoint(artifact))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasImporterWorkingArtifacts(string slotPath)
        {
            string[] workingSuffixes = { ".importing", ".previous", ".import-ready" };
            foreach (string suffix in workingSuffixes)
            {
                string artifact = slotPath + suffix;
                if (Directory.Exists(artifact) || File.Exists(artifact))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasAnyProtectedImporterArtifact(string slotPath, List<string> protectedPaths)
        {
            foreach (string suffix in ImporterSuffixes)
            {
                if (IsPathProtected(slotPath + suffix, protectedPaths))
                {
                    return true;
                }
            }

            return false;
        }

        private static string StripImporterSuffix(string name)
        {
            foreach (string suffix in ImporterSuffixes)
            {
                if (name.EndsWith(suffix, StringComparison.Ordinal))
                {
                    return name.Substring(0, name.Length - suffix.Length);
                }
            }

            return name;
        }

        private static List<string> NormalizeProtectedPaths(IEnumerable<string> protectedPaths)
        {
            var result = new List<string>();
            if (protectedPaths == null)
            {
                return result;
            }

            foreach (string path in protectedPaths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                try
                {
                    result.Add(TrimSeparators(Path.GetFullPath(path)));
                }
                catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    // Ignore malformed paths.
                }
            }

            return result;
        }

        private static bool IsPathProtected(string candidate, List<string> protectedPaths)
        {
            string normalizedCandidate = TrimSeparators(candidate);
            string candidatePrefix = normalizedCandidate + Path.DirectorySeparatorChar;
            foreach (string protectedPath in protectedPaths)
            {
                if (string.Equals(normalizedCandidate, protectedPath, PathComparison))
                {
                    return true;
                }

                string protectedPrefix = protectedPath + Path.DirectorySeparatorChar;
                if (normalizedCandidate.StartsWith(protectedPrefix, PathComparison) ||
                    protectedPath.StartsWith(candidatePrefix, PathComparison))
                {
                    return true;
                }
            }

            return false;
        }

        private static void TryDeleteEntryIfNotSymlink(string fullPath)
        {
            try
            {
                if (IsSymlinkOrReparsePoint(fullPath))
                {
                    return;
                }

                if (Directory.Exists(fullPath))
                {
                    Directory.Delete(fullPath, recursive: true);
                }
                else if (File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                EngineLogger.LogWarning($"Unable to remove stale managed game data entry '{fullPath}': {exception.Message}");
            }
        }

        private static void TryDeleteFileIfNotSymlink(string fullPath)
        {
            try
            {
                if (IsSymlinkOrReparsePoint(fullPath))
                {
                    return;
                }

                if (File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                EngineLogger.LogWarning($"Unable to remove stale managed game data marker '{fullPath}': {exception.Message}");
            }
        }

        private static string TrimSeparators(string path) => GameSettings.TrimDirectorySeparators(path);

        private static StringComparison PathComparison =>
            Path.DirectorySeparatorChar == '\\' || RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

        private static StringComparer PathComparer =>
            PathComparison == StringComparison.OrdinalIgnoreCase
                ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal;
    }
}
