// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Editor
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Xml.Linq;
    using Pal3.Game.Constants;
    using UnityEditor;
    using UnityEditor.Build;
    using UnityEditor.Build.Reporting;
    using UnityEngine;

    [Serializable]
    public sealed class AndroidIconSlotInspection
    {
        public string Kind;
        public int Width;
        public int Height;
        public int LayerCount;
        public string[] LayerAssetPaths;
        public string[] LayerGuids;
    }

    [Serializable]
    public sealed class AndroidIconValidationReport
    {
        public string ExpectedVariant;
        public bool IsValid;
        public string ActiveProductName;
        public string AndroidApplicationIdentifier;
        public string[] SupportedKinds;
        public string SourceIconPath;
        public string AdaptiveBackgroundPath;
        public string AdaptiveForegroundPath;
        public string RoundIconPath;
        public AndroidAdaptiveLayerAnalysis AdaptiveAnalysis;
        public AndroidRoundIconAnalysis RoundAnalysis;
        public AndroidIconSlotInspection[] Slots;
        public string[] Errors;
    }

    [Serializable]
    public sealed class AndroidIconsFullInspectionReport
    {
        public string UnityVersion;
        public string ActiveBuildVariant;
        public string FinalAppliedVariant;
        public string OutputDirectory;
        public AndroidIconValidationReport[] VariantReports;
        public string[] PreviewFiles;
    }

    public sealed class AndroidAppIconBuildPreprocessor : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report == null || report.summary.platform != BuildTarget.Android)
            {
                return;
            }

            try
            {
                AndroidAppIconPipeline.EnsureAndValidateForBuild(GameConstants.AppName);
            }
            catch (Exception ex)
            {
                throw new BuildFailedException($"[{nameof(AndroidAppIconBuildPreprocessor)}] {ex.Message}");
            }
        }
    }

    public sealed class AndroidGradleFallbackIconPostProcessor : UnityEditor.Android.IPostGenerateGradleAndroidProject
    {
        public int callbackOrder => 0;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            try
            {
                string resources = AndroidAppIconPipeline.ResolveGeneratedGradleLauncherResDirectory(path);
                string stringsPath = Path.Combine(resources, "values", "strings.xml");
                var strings = XDocument.Load(stringsPath);
                strings.Root.Elements("string").Single(entry => (string)entry.Attribute("name") == "app_name").Value = GameConstants.AppNameCNShort;
                strings.Save(stringsPath);

                int replaced = AndroidAppIconPipeline.ReplaceGradleFallbackAppIcons(path, GameConstants.AppName);
                Debug.Log(
                    $"[{nameof(AndroidGradleFallbackIconPostProcessor)}] Replaced {replaced} Android raster fallback " +
                    $"app_icon.png file(s) for variant '{GameConstants.AppName}'.");
            }
            catch (Exception ex)
            {
                throw new BuildFailedException($"[{nameof(AndroidGradleFallbackIconPostProcessor)}] {ex.Message}");
            }
        }
    }

    public static class AndroidAppIconPipeline
    {
        public const string GeneratedIconsFolder = "Assets/Settings/AndroidIcons";

        public static readonly string[] SupportedVariants =
        {
            "PAL3",
            "PAL3A",
        };

        public static readonly int[] ExpectedAdaptiveIconSizes =
        {
            432,
            324,
            216,
            162,
            108,
            81,
        };

        private const string OutputDirArg = "-androidIconOutputDir";
        private const string FinalVariantArg = "-androidIconFinalVariant";

        public readonly struct VariantIconAssets
        {
            public VariantIconAssets(
                Texture2D legacyIcon,
                Texture2D roundIcon,
                Texture2D adaptiveBackground,
                Texture2D adaptiveForeground)
            {
                LegacyIcon = legacyIcon;
                RoundIcon = roundIcon;
                AdaptiveBackground = adaptiveBackground;
                AdaptiveForeground = adaptiveForeground;
            }

            public Texture2D LegacyIcon
            {
                get;
            }

            public Texture2D RoundIcon
            {
                get;
            }

            public Texture2D AdaptiveBackground
            {
                get;
            }

            public Texture2D AdaptiveForeground
            {
                get;
            }
        }

        public static string GetSourceIconAssetPath(string variant)
        {
            ValidateVariantName(variant);
            return $"Assets/Settings/AppIcons/game-icon-{variant}.png";
        }

        public static string GetAdaptiveBackgroundAssetPath(string variant)
        {
            ValidateVariantName(variant);
            return $"{GeneratedIconsFolder}/android-icon-{variant}-adaptive-bg.png";
        }

        public static string GetAdaptiveForegroundAssetPath(string variant)
        {
            ValidateVariantName(variant);
            return $"{GeneratedIconsFolder}/android-icon-{variant}-adaptive-fg.png";
        }

        public static string GetRoundIconAssetPath(string variant)
        {
            ValidateVariantName(variant);
            return $"{GeneratedIconsFolder}/android-icon-{variant}-round.png";
        }

        public static string GetOtherVariant(string variant)
        {
            ValidateVariantName(variant);
            return string.Equals(variant, "PAL3", StringComparison.Ordinal) ? "PAL3A" : "PAL3";
        }

#if PAL3
        [MenuItem("PAL3/Android Icons/Regenerate and Apply (Both Variants)", priority = 2100)]
#elif PAL3A
        [MenuItem("PAL3A/Android Icons/Regenerate and Apply (Both Variants)", priority = 2100)]
#endif
        public static void ApplyForCurrentVariantAndValidate()
        {
            EnsureGeneratedIconAssetsForAllVariants();
            ApplyAndroidIconsForVariant(GameConstants.AppName, requireAndroidModule: true);
            AssetDatabase.SaveAssets();

            if (!ValidateAndroidIconsForVariant(GameConstants.AppName, out AndroidIconValidationReport report, validateActiveProductIdentity: true))
            {
                throw new InvalidOperationException(FormatValidationFailure(report));
            }

            Debug.Log($"[{nameof(AndroidAppIconPipeline)}] Regenerated Android icons for all variants and validated active variant '{GameConstants.AppName}'.");
        }

#if PAL3
        [MenuItem("PAL3/Android Icons/Validate Current Variant", priority = 2101)]
#elif PAL3A
        [MenuItem("PAL3A/Android Icons/Validate Current Variant", priority = 2101)]
#endif
        public static void ValidateCurrentVariant()
        {
            if (!ValidateAndroidIconsForVariant(GameConstants.AppName, out AndroidIconValidationReport report, validateActiveProductIdentity: true))
            {
                throw new InvalidOperationException(FormatValidationFailure(report));
            }

            Debug.Log($"[{nameof(AndroidAppIconPipeline)}] Validation passed for '{GameConstants.AppName}' ({report.Slots.Length} slots checked).");
        }

#if PAL3
        [MenuItem("PAL3/Android Icons/Generate AFTER Previews", priority = 2102)]
#elif PAL3A
        [MenuItem("PAL3A/Android Icons/Generate AFTER Previews", priority = 2102)]
#endif
        public static void GenerateAfterPreviews()
        {
            string outputDir = ResolveOutputDirectory();
            EnsureGeneratedIconAssetsForAllVariants();
            string[] previews = RenderAfterPreviewsForAllVariants(outputDir);
            Debug.Log($"[{nameof(AndroidAppIconPipeline)}] Generated AFTER previews: {string.Join(", ", previews)}");
        }

        public static void GenerateApplyValidateAndPreviewAll()
        {
            string outputDir = ResolveOutputDirectory();
            string finalVariant = ResolveFinalVariant();

            Directory.CreateDirectory(outputDir);
            EnsureGeneratedIconAssetsForAllVariants();

            string firstVariant = GetOtherVariant(finalVariant);
            string[] variantOrder = { firstVariant, finalVariant };
            List<AndroidIconValidationReport> reports = new List<AndroidIconValidationReport>();

            foreach (string variant in variantOrder)
            {
                ApplyAndroidIconsForVariant(variant, requireAndroidModule: true);
                bool checkIdentity = string.Equals(variant, GameConstants.AppName, StringComparison.Ordinal);
                bool valid = ValidateAndroidIconsForVariant(variant, out AndroidIconValidationReport report, validateActiveProductIdentity: checkIdentity);
                reports.Add(report);

                if (!valid)
                {
                    WriteInspectionJson(outputDir, finalVariant, reports.ToArray(), Array.Empty<string>());
                    throw new InvalidOperationException(FormatValidationFailure(report));
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            string[] previewFiles = RenderAfterPreviewsForAllVariants(outputDir);
            string reportPath = WriteInspectionJson(outputDir, finalVariant, reports.ToArray(), previewFiles);

            Debug.Log(
                $"[{nameof(AndroidAppIconPipeline)}] Completed generate/apply/validate/preview for PAL3 & PAL3A. " +
                $"Final applied variant: {finalVariant}. Report: {reportPath}");
        }

        public static void EnsureGeneratedIconAssetsForAllVariants()
        {
            foreach (string variant in SupportedVariants)
            {
                EnsureGeneratedIconAssetsForVariant(variant);
            }
        }

        public static VariantIconAssets EnsureGeneratedIconAssetsForVariant(string variant)
        {
            ValidateVariantName(variant);

            string sourceAssetPath = GetSourceIconAssetPath(variant);
            Color32[] sourcePixels = ReadPngPixelsFromAsset(sourceAssetPath, out int sourceWidth, out int sourceHeight);
            Color32 backdropColor = AndroidAppIconImageBuilder.GetBackdropColor(variant);

            Color32[] bgPixels = AndroidAppIconImageBuilder.BuildAdaptiveBackgroundPixels(backdropColor);
            Color32[] fgPixels = AndroidAppIconImageBuilder.BuildAdaptiveForegroundPixels(
                sourcePixels,
                sourceWidth,
                sourceHeight,
                backdropColor);
            Color32[] roundPixels = AndroidAppIconImageBuilder.BuildRoundIconPixels(
                sourcePixels,
                sourceWidth,
                sourceHeight,
                backdropColor);

            string bgAssetPath = GetAdaptiveBackgroundAssetPath(variant);
            string fgAssetPath = GetAdaptiveForegroundAssetPath(variant);
            string roundAssetPath = GetRoundIconAssetPath(variant);

            EnsureFolderExists(GeneratedIconsFolder);

            WritePngAssetIfChanged(
                bgAssetPath,
                bgPixels,
                AndroidAppIconImageBuilder.AdaptiveCanvasSize,
                AndroidAppIconImageBuilder.AdaptiveCanvasSize,
                isOpaqueBackground: true);
            WritePngAssetIfChanged(
                fgAssetPath,
                fgPixels,
                AndroidAppIconImageBuilder.AdaptiveCanvasSize,
                AndroidAppIconImageBuilder.AdaptiveCanvasSize,
                isOpaqueBackground: false);
            WritePngAssetIfChanged(
                roundAssetPath,
                roundPixels,
                AndroidAppIconImageBuilder.RoundCanvasSize,
                AndroidAppIconImageBuilder.RoundCanvasSize,
                isOpaqueBackground: false);

            Texture2D legacyIcon = AssetDatabase.LoadAssetAtPath<Texture2D>(sourceAssetPath);
            Texture2D roundIcon = AssetDatabase.LoadAssetAtPath<Texture2D>(roundAssetPath);
            Texture2D adaptiveBg = AssetDatabase.LoadAssetAtPath<Texture2D>(bgAssetPath);
            Texture2D adaptiveFg = AssetDatabase.LoadAssetAtPath<Texture2D>(fgAssetPath);

            if (legacyIcon == null)
            {
                throw new InvalidOperationException($"Failed to load legacy source icon asset: {sourceAssetPath}");
            }

            if (roundIcon == null || adaptiveBg == null || adaptiveFg == null)
            {
                throw new InvalidOperationException(
                    $"Failed to load generated Android icon assets for '{variant}': " +
                    $"round={roundIcon != null}, bg={adaptiveBg != null}, fg={adaptiveFg != null}.");
            }

            return new VariantIconAssets(legacyIcon, roundIcon, adaptiveBg, adaptiveFg);
        }

        public static bool ApplyAndroidIconsForVariant(string variant, bool requireAndroidModule = true)
        {
            ValidateVariantName(variant);
            VariantIconAssets assets = EnsureGeneratedIconAssetsForVariant(variant);

            if (!TryGetSupportedAndroidIconKinds(
                out bool hasLegacy,
                out PlatformIconKind legacyKind,
                out bool hasRound,
                out PlatformIconKind roundKind,
                out PlatformIconKind adaptiveKind,
                out string kindError))
            {
                if (requireAndroidModule)
                {
                    throw new InvalidOperationException(kindError);
                }

                Debug.LogWarning($"[{nameof(AndroidAppIconPipeline)}] {kindError}");
                return false;
            }

            if (hasLegacy)
            {
                ApplySingleLayerKind(legacyKind, assets.LegacyIcon, "Legacy");
            }

            if (hasRound)
            {
                ApplySingleLayerKind(roundKind, assets.RoundIcon, "Round");
            }

            ApplyAdaptiveKind(adaptiveKind, assets.AdaptiveBackground, assets.AdaptiveForeground);

            return true;
        }

        public static void EnsureAndValidateForBuild(string variant)
        {
            ValidateVariantName(variant);

            if (!ValidateAndroidIconsForVariant(variant, out AndroidIconValidationReport report, validateActiveProductIdentity: false))
            {
                ApplyAndroidIconsForVariant(variant, requireAndroidModule: true);
                AssetDatabase.SaveAssets();

                if (!ValidateAndroidIconsForVariant(variant, out report, validateActiveProductIdentity: false))
                {
                    throw new InvalidOperationException(FormatValidationFailure(report));
                }
            }
        }

        public static int ReplaceGradleFallbackAppIcons(string gradleCallbackPath, string variant)
        {
            ValidateVariantName(variant);

            string launcherResDir = ResolveGeneratedGradleLauncherResDirectory(gradleCallbackPath);
            string[] mipmapDirs = Directory.GetDirectories(launcherResDir, "mipmap-*", SearchOption.TopDirectoryOnly)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            List<string> fallbackIconPaths = new List<string>();
            foreach (string mipmapDir in mipmapDirs)
            {
                string folderName = Path.GetFileName(mipmapDir);
                if (folderName.StartsWith("mipmap-anydpi", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string candidate = Path.Combine(mipmapDir, "app_icon.png");
                if (File.Exists(candidate))
                {
                    fallbackIconPaths.Add(candidate);
                }
            }

            if (fallbackIconPaths.Count == 0)
            {
                throw new InvalidOperationException(
                    $"No raster fallback mipmap-*/app_icon.png found under generated Android launcher resources: '{launcherResDir}'.");
            }

            Color32[] sourcePixels = ReadPngPixelsFromAsset(GetSourceIconAssetPath(variant), out int sourceWidth, out int sourceHeight);
            int replacedCount = 0;

            foreach (string fallbackPath in fallbackIconPaths)
            {
                ReadPngDimensionsFromFile(fallbackPath, out int targetWidth, out int targetHeight);
                if (targetWidth < 16 || targetHeight < 16 || targetWidth > 1024 || targetHeight > 1024)
                {
                    throw new InvalidOperationException(
                        $"Fallback icon '{fallbackPath}' has out-of-bounds dimensions {targetWidth}x{targetHeight}.");
                }

                Color32[] resized = AndroidAppIconImageBuilder.ResampleArea(
                    sourcePixels,
                    sourceWidth,
                    sourceHeight,
                    targetWidth,
                    targetHeight);
                byte[] encoded = EncodePixelsToPng(resized, targetWidth, targetHeight);
                File.WriteAllBytes(fallbackPath, encoded);
                replacedCount++;
            }

            return replacedCount;
        }

        public static bool ValidateAndroidIconsForVariant(
            string expectedVariant,
            out AndroidIconValidationReport report,
            bool validateActiveProductIdentity = false)
        {
            ValidateVariantName(expectedVariant);

            string expectedLegacyPath = GetSourceIconAssetPath(expectedVariant);
            string expectedBgPath = GetAdaptiveBackgroundAssetPath(expectedVariant);
            string expectedFgPath = GetAdaptiveForegroundAssetPath(expectedVariant);
            string expectedRoundPath = GetRoundIconAssetPath(expectedVariant);

            List<string> errors = new List<string>();
            List<AndroidIconSlotInspection> slotInspections = new List<AndroidIconSlotInspection>();

            report = new AndroidIconValidationReport
            {
                ExpectedVariant = expectedVariant,
                ActiveProductName = PlayerSettings.productName,
                AndroidApplicationIdentifier = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android),
                SourceIconPath = expectedLegacyPath,
                AdaptiveBackgroundPath = expectedBgPath,
                AdaptiveForegroundPath = expectedFgPath,
                RoundIconPath = expectedRoundPath,
            };

            if (validateActiveProductIdentity)
            {
                if (!string.Equals(PlayerSettings.productName, expectedVariant, StringComparison.Ordinal))
                {
                    errors.Add($"PlayerSettings.productName is '{PlayerSettings.productName}', expected '{expectedVariant}'.");
                }

                string expectedAppId = $"{GameConstants.AppIdentifierPrefix}.{expectedVariant}";
                string actualAppId = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
                if (!string.Equals(actualAppId, expectedAppId, StringComparison.Ordinal))
                {
                    errors.Add($"Android applicationIdentifier is '{actualAppId}', expected '{expectedAppId}'.");
                }
            }

            Color32[] sourcePixels = null;
            int sourceWidth = 0;
            int sourceHeight = 0;
            if (!TryReadPngPixelsFromAsset(expectedLegacyPath, out sourcePixels, out sourceWidth, out sourceHeight, out string sourceErr))
            {
                errors.Add($"Source icon error ({expectedLegacyPath}): {sourceErr}");
            }

            ValidateImporterSettings(expectedBgPath, isOpaqueBackground: true, errors);
            ValidateImporterSettings(expectedFgPath, isOpaqueBackground: false, errors);
            ValidateImporterSettings(expectedRoundPath, isOpaqueBackground: false, errors);

            bool hasBg = TryReadPngPixelsFromAsset(expectedBgPath, out Color32[] bgPixels, out int bgW, out int bgH, out string bgErr);
            if (!hasBg)
            {
                errors.Add($"Adaptive background error ({expectedBgPath}): {bgErr}");
            }

            bool hasFg = TryReadPngPixelsFromAsset(expectedFgPath, out Color32[] fgPixels, out int fgW, out int fgH, out string fgErr);
            if (!hasFg)
            {
                errors.Add($"Adaptive foreground error ({expectedFgPath}): {fgErr}");
            }

            if (hasBg && hasFg)
            {
                AndroidAdaptiveLayerAnalysis adaptiveAnalysis = AndroidAppIconImageBuilder.AnalyzeAdaptiveLayers(
                    bgPixels,
                    bgW,
                    bgH,
                    fgPixels,
                    fgW,
                    fgH,
                    sourcePixels,
                    sourceWidth,
                    sourceHeight);
                report.AdaptiveAnalysis = adaptiveAnalysis;

                if (!adaptiveAnalysis.IsValid)
                {
                    errors.Add(
                        $"Adaptive layer analysis failed for '{expectedVariant}': " +
                        $"bg={adaptiveAnalysis.BackgroundWidth}x{adaptiveAnalysis.BackgroundHeight} (minAlpha={adaptiveAnalysis.MinBackgroundAlpha}), " +
                        $"fg={adaptiveAnalysis.ForegroundWidth}x{adaptiveAnalysis.ForegroundHeight} " +
                        $"(opaque={adaptiveAnalysis.OpaqueForegroundPixels}, transparent={adaptiveAnalysis.TransparentForegroundPixels}, " +
                        $"maxRadius={adaptiveAnalysis.MaxForegroundRadiusPx:F2}/{adaptiveAnalysis.SafeCircleRadiusPx:F2}, " +
                        $"outsideSafe={adaptiveAnalysis.OutsideSafeCirclePixels}, " +
                        $"clipped[circle={adaptiveAnalysis.ClippedCirclePixels},squircle={adaptiveAnalysis.ClippedSquirclePixels}," +
                        $"rounded={adaptiveAnalysis.ClippedRoundedSquarePixels},teardrop={adaptiveAnalysis.ClippedTeardropPixels}], " +
                        $"fidelityMean={adaptiveAnalysis.SourceFidelityMeanAbsDiff:F2}, fidelityMax={adaptiveAnalysis.SourceFidelityMaxChannelDiff:F2}).");
                }
            }

            bool hasRound = TryReadPngPixelsFromAsset(expectedRoundPath, out Color32[] roundPixels, out int roundW, out int roundH, out string roundErr);
            if (!hasRound)
            {
                errors.Add($"Round icon error ({expectedRoundPath}): {roundErr}");
            }
            else
            {
                AndroidRoundIconAnalysis roundAnalysis = AndroidAppIconImageBuilder.AnalyzeRoundIcon(
                    roundPixels,
                    roundW,
                    roundH,
                    AndroidAppIconImageBuilder.GetBackdropColor(expectedVariant),
                    sourcePixels,
                    sourceWidth,
                    sourceHeight);
                report.RoundAnalysis = roundAnalysis;

                if (!roundAnalysis.IsValid)
                {
                    errors.Add(
                        $"Round icon analysis failed for '{expectedVariant}': " +
                        $"size={roundAnalysis.Width}x{roundAnalysis.Height}, maxCornerAlpha={roundAnalysis.MaxCornerAlpha}, " +
                        $"minArtworkAlpha={roundAnalysis.MinArtworkAlpha}, outsideDisc={roundAnalysis.OutsideDiscPixels}, " +
                        $"fidelityMean={roundAnalysis.SourceFidelityMeanAbsDiff:F2}, fidelityMax={roundAnalysis.SourceFidelityMaxChannelDiff:F2}.");
                }
            }

            PlatformIconKind[] supportedKinds = GetSupportedAndroidIconKinds();
            report.SupportedKinds = supportedKinds.Select(k => k.ToString()).ToArray();

            bool hasLegacyKind = false;
            if (!TryGetSupportedAndroidIconKinds(
                out hasLegacyKind,
                out PlatformIconKind legacyKind,
                out bool hasRoundKind,
                out PlatformIconKind roundKind,
                out PlatformIconKind adaptiveKind,
                out string kindError))
            {
                errors.Add(kindError);
            }
            else
            {
                if (hasLegacyKind)
                {
                    ValidatePlatformIconKindSlots(
                        legacyKind,
                        "Legacy",
                        new[] { expectedLegacyPath },
                        null,
                        slotInspections,
                        errors);
                }

                if (hasRoundKind)
                {
                    ValidatePlatformIconKindSlots(
                        roundKind,
                        "Round",
                        new[] { expectedRoundPath },
                        null,
                        slotInspections,
                        errors);
                }

                ValidatePlatformIconKindSlots(
                    adaptiveKind,
                    "Adaptive",
                    new[] { expectedBgPath, expectedFgPath },
                    ExpectedAdaptiveIconSizes,
                    slotInspections,
                    errors);
            }

            Texture2D[] legacyAppIcons = PlayerSettings.GetIcons(NamedBuildTarget.Android, IconKind.Application);
            if (legacyAppIcons != null)
            {
                for (int i = 0; i < legacyAppIcons.Length; i++)
                {
                    Texture2D icon = legacyAppIcons[i];
                    string iconPath = icon != null ? AssetDatabase.GetAssetPath(icon) : string.Empty;

                    if (hasLegacyKind)
                    {
                        if (!string.Equals(iconPath, expectedLegacyPath, StringComparison.Ordinal))
                        {
                            errors.Add(
                                $"PlayerSettings.GetIcons(Android, Application)[{i}] is '{iconPath}', expected '{expectedLegacyPath}'.");
                        }
                    }
                    else if (!string.IsNullOrEmpty(iconPath)
                        && !string.Equals(iconPath, expectedBgPath, StringComparison.Ordinal)
                        && !string.Equals(iconPath, expectedLegacyPath, StringComparison.Ordinal))
                    {
                        errors.Add(
                            $"PlayerSettings.GetIcons(Android, Application)[{i}] is unexpected asset '{iconPath}' for variant '{expectedVariant}'.");
                    }
                }
            }

            report.Slots = slotInspections.ToArray();
            report.Errors = errors.ToArray();
            report.IsValid = errors.Count == 0;
            return report.IsValid;
        }

        public static string[] RenderAfterPreviewsForAllVariants(string outputDirectory)
        {
            if (string.IsNullOrWhiteSpace(outputDirectory))
            {
                throw new ArgumentException("Output directory must not be empty.", nameof(outputDirectory));
            }

            Directory.CreateDirectory(outputDirectory);
            List<string> paths = new List<string>();

            foreach (string variant in SupportedVariants)
            {
                string previewPath = RenderAfterPreviewForVariant(variant, outputDirectory);
                paths.Add(previewPath);
                paths.Add(Path.Combine(outputDirectory, $"motion-preview-{variant}.png"));
            }

            return paths.ToArray();
        }

        public static string RenderAfterPreviewForVariant(string variant, string outputDirectory)
        {
            ValidateVariantName(variant);
            EnsureGeneratedIconAssetsForVariant(variant);
            Directory.CreateDirectory(outputDirectory);

            Color32[] legacyPixels = ReadPngPixelsFromAsset(GetSourceIconAssetPath(variant), out int legacyW, out int legacyH);
            Color32[] roundPixels = ReadPngPixelsFromAsset(GetRoundIconAssetPath(variant), out int roundW, out int roundH);
            Color32[] bgPixels = ReadPngPixelsFromAsset(GetAdaptiveBackgroundAssetPath(variant), out int bgW, out int bgH);
            Color32[] fgPixels = ReadPngPixelsFromAsset(GetAdaptiveForegroundAssetPath(variant), out int fgW, out int fgH);

            Color32[] sheetPixels = AndroidAppIconImageBuilder.RenderAfterPreviewSheet(
                variant,
                legacyPixels,
                legacyW,
                legacyH,
                roundPixels,
                roundW,
                roundH,
                bgPixels,
                bgW,
                bgH,
                fgPixels,
                fgW,
                fgH,
                out int outWidth,
                out int outHeight);

            string outputPath = Path.Combine(outputDirectory, $"after-preview-{variant}.png");
            byte[] pngBytes = EncodePixelsToPng(sheetPixels, outWidth, outHeight);
            File.WriteAllBytes(outputPath, pngBytes);
            Color32[] motionPixels = AndroidAppIconImageBuilder.RenderMotionPreviewSheet(
                variant, bgPixels, fgPixels, out int motionWidth, out int motionHeight);
            File.WriteAllBytes(
                Path.Combine(outputDirectory, $"motion-preview-{variant}.png"),
                EncodePixelsToPng(motionPixels, motionWidth, motionHeight));
            return outputPath;
        }

        public static PlatformIconKind[] GetSupportedAndroidIconKinds()
        {
            return PlayerSettings.GetSupportedIconKinds(NamedBuildTarget.Android) ?? Array.Empty<PlatformIconKind>();
        }

        public static bool TryGetSupportedAndroidIconKinds(
            out bool hasLegacy,
            out PlatformIconKind legacyKind,
            out bool hasRound,
            out PlatformIconKind roundKind,
            out PlatformIconKind adaptiveKind,
            out string error)
        {
            hasLegacy = false;
            legacyKind = default;
            hasRound = false;
            roundKind = default;
            adaptiveKind = default;

            bool hasAdaptive = false;
            PlatformIconKind[] supportedKinds = GetSupportedAndroidIconKinds();

            foreach (PlatformIconKind kind in supportedKinds)
            {
                string name = kind.ToString();
                if (!hasLegacy && string.Equals(name, "Legacy", StringComparison.OrdinalIgnoreCase))
                {
                    legacyKind = kind;
                    hasLegacy = true;
                }
                else if (!hasRound && name.StartsWith("Round", StringComparison.OrdinalIgnoreCase))
                {
                    roundKind = kind;
                    hasRound = true;
                }
                else if (!hasAdaptive && IsAdaptiveIconKind(kind, name))
                {
                    adaptiveKind = kind;
                    hasAdaptive = true;
                }
            }

            if (hasAdaptive)
            {
                error = null;
                return true;
            }

            string listed = supportedKinds.Length > 0
                ? string.Join(", ", supportedKinds.Select(k => k.ToString()))
                : "(none)";
            error = $"Android Adaptive PlatformIconKind is unavailable (supported kinds: {listed}). Ensure Unity Android Build Support is installed.";
            return false;
        }

        private static bool IsAdaptiveIconKind(PlatformIconKind kind, string name)
        {
#if UNITY_ANDROID
            if (kind.Equals(UnityEditor.Android.AndroidPlatformIconKind.Adaptive))
            {
                return true;
            }
#endif

            return string.Equals(name, "Adaptive", StringComparison.OrdinalIgnoreCase);
        }

        private static void ApplySingleLayerKind(PlatformIconKind kind, Texture2D texture, string label)
        {
            PlatformIcon[] icons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, kind);
            if (icons == null || icons.Length == 0)
            {
                throw new InvalidOperationException($"PlayerSettings.GetPlatformIcons(Android, {label}) returned no icon slots.");
            }

            foreach (PlatformIcon icon in icons)
            {
                icon.SetTextures(new[] { texture });
            }

            PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, kind, icons);
        }

        private static void ApplyAdaptiveKind(PlatformIconKind adaptiveKind, Texture2D background, Texture2D foreground)
        {
            PlatformIcon[] icons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, adaptiveKind);
            if (icons == null || icons.Length == 0)
            {
                throw new InvalidOperationException("PlayerSettings.GetPlatformIcons(Android, Adaptive) returned no icon slots.");
            }

            foreach (PlatformIcon icon in icons)
            {
                // Unity 6.7 adds an optional monochrome layer to the adaptive slots.
                int layerCount = Math.Max(2, icon.minLayerCount);
                if (layerCount > 3 || icon.maxLayerCount < layerCount)
                {
                    throw new InvalidOperationException(
                        $"Android Adaptive slot {icon.width}x{icon.height} has unsupported layers (min={icon.minLayerCount}, max={icon.maxLayerCount}).");
                }

                var textures = new Texture2D[layerCount];
                textures[0] = background;
                textures[1] = foreground;
                icon.SetTextures(textures);
            }

            PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, adaptiveKind, icons);
        }

        private static void ValidatePlatformIconKindSlots(
            PlatformIconKind kind,
            string kindLabel,
            string[] expectedLayerPaths,
            int[] expectedSizes,
            List<AndroidIconSlotInspection> inspections,
            List<string> errors)
        {
            PlatformIcon[] icons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, kind);
            if (icons == null || icons.Length == 0)
            {
                errors.Add($"Android PlatformIcons for '{kindLabel}' returned no slots.");
                return;
            }

            if (expectedSizes != null)
            {
                int[] actualSizes = icons.Select(icon => icon.width).ToArray();
                if (icons.Length != expectedSizes.Length
                    || !expectedSizes.All(size => icons.Any(icon => icon.width == size && icon.height == size)))
                {
                    errors.Add(
                        $"Android {kindLabel} icon sizes mismatch: actual=[{string.Join(",", actualSizes)}], " +
                        $"expected=[{string.Join(",", expectedSizes)}].");
                }
            }

            for (int slotIndex = 0; slotIndex < icons.Length; slotIndex++)
            {
                PlatformIcon icon = icons[slotIndex];
                Texture2D[] textures = icon.GetTextures() ?? Array.Empty<Texture2D>();
                string[] paths = new string[textures.Length];
                string[] guids = new string[textures.Length];

                for (int layer = 0; layer < textures.Length; layer++)
                {
                    Texture2D tex = textures[layer];
                    paths[layer] = tex != null ? AssetDatabase.GetAssetPath(tex) : string.Empty;
                    guids[layer] = !string.IsNullOrEmpty(paths[layer]) ? AssetDatabase.AssetPathToGUID(paths[layer]) : string.Empty;
                }

                inspections.Add(new AndroidIconSlotInspection
                {
                    Kind = kindLabel,
                    Width = icon.width,
                    Height = icon.height,
                    LayerCount = textures.Length,
                    LayerAssetPaths = paths,
                    LayerGuids = guids,
                });

                if (textures.Length < expectedLayerPaths.Length)
                {
                    errors.Add(
                        $"Android {kindLabel} slot {icon.width}x{icon.height} has {textures.Length} layer(s), " +
                        $"expected {expectedLayerPaths.Length}.");
                    continue;
                }

                for (int layer = 0; layer < expectedLayerPaths.Length; layer++)
                {
                    if (textures[layer] == null)
                    {
                        errors.Add(
                            $"Android {kindLabel} slot {icon.width}x{icon.height} layer {layer} is null " +
                            $"(expected '{expectedLayerPaths[layer]}'). Missing adaptive foreground causes Unity default branding fallback.");
                        continue;
                    }

                    if (!string.Equals(paths[layer], expectedLayerPaths[layer], StringComparison.Ordinal))
                    {
                        errors.Add(
                            $"Android {kindLabel} slot {icon.width}x{icon.height} layer {layer} is '{paths[layer]}', " +
                            $"expected '{expectedLayerPaths[layer]}'.");
                    }
                }

                if (expectedLayerPaths.Length >= 2 && textures[0] != null && textures[1] != null
                    && ReferenceEquals(textures[0], textures[1]))
                {
                    errors.Add(
                        $"Android {kindLabel} slot {icon.width}x{icon.height} reuses the exact same texture for background and foreground.");
                }
            }
        }

        private static void ValidateImporterSettings(string assetPath, bool isOpaqueBackground, List<string> errors)
        {
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
            {
                errors.Add($"TextureImporter not found for '{assetPath}'.");
                return;
            }

            if (importer.textureType != TextureImporterType.Default)
            {
                errors.Add($"Importer '{assetPath}' textureType is {importer.textureType}, expected Default.");
            }

            if (importer.npotScale != TextureImporterNPOTScale.None)
            {
                errors.Add($"Importer '{assetPath}' npotScale is {importer.npotScale}, expected None.");
            }

            if (importer.mipmapEnabled)
            {
                errors.Add($"Importer '{assetPath}' mipmapEnabled is true, expected false.");
            }

            if (importer.textureCompression != TextureImporterCompression.Uncompressed)
            {
                errors.Add($"Importer '{assetPath}' textureCompression is {importer.textureCompression}, expected Uncompressed.");
            }

            TextureImporterAlphaSource expectedAlphaSource = isOpaqueBackground
                ? TextureImporterAlphaSource.None
                : TextureImporterAlphaSource.FromInput;
            if (importer.alphaSource != expectedAlphaSource)
            {
                errors.Add($"Importer '{assetPath}' alphaSource is {importer.alphaSource}, expected {expectedAlphaSource}.");
            }

            if (!isOpaqueBackground && !importer.alphaIsTransparency)
            {
                errors.Add($"Importer '{assetPath}' alphaIsTransparency is false, expected true.");
            }
        }

        private static void WritePngAssetIfChanged(
            string assetPath,
            Color32[] pixels,
            int width,
            int height,
            bool isOpaqueBackground)
        {
            byte[] encoded = EncodePixelsToPng(pixels, width, height);
            string fullPath = GetAbsoluteProjectPath(assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));

            bool fileChanged = !File.Exists(fullPath) || !BytesEqual(File.ReadAllBytes(fullPath), encoded);
            if (fileChanged)
            {
                File.WriteAllBytes(fullPath, encoded);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            }
            else if (AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath) == null)
            {
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            }

            ConfigureIconTextureImporter(assetPath, isOpaqueBackground);
        }

        private static void ConfigureIconTextureImporter(string assetPath, bool isOpaqueBackground)
        {
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
            {
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
                importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            }

            if (importer == null)
            {
                throw new InvalidOperationException($"TextureImporter unavailable for generated icon: {assetPath}");
            }

            TextureImporterAlphaSource targetAlphaSource = isOpaqueBackground
                ? TextureImporterAlphaSource.None
                : TextureImporterAlphaSource.FromInput;
            bool targetAlphaIsTransparency = !isOpaqueBackground;

            bool dirty = false;

            if (importer.textureType != TextureImporterType.Default)
            {
                importer.textureType = TextureImporterType.Default;
                dirty = true;
            }

            if (importer.textureShape != TextureImporterShape.Texture2D)
            {
                importer.textureShape = TextureImporterShape.Texture2D;
                dirty = true;
            }

            if (!importer.sRGBTexture)
            {
                importer.sRGBTexture = true;
                dirty = true;
            }

            if (importer.mipmapEnabled)
            {
                importer.mipmapEnabled = false;
                dirty = true;
            }

            if (importer.npotScale != TextureImporterNPOTScale.None)
            {
                importer.npotScale = TextureImporterNPOTScale.None;
                dirty = true;
            }

            if (importer.wrapMode != TextureWrapMode.Clamp)
            {
                importer.wrapMode = TextureWrapMode.Clamp;
                dirty = true;
            }

            if (importer.filterMode != FilterMode.Bilinear)
            {
                importer.filterMode = FilterMode.Bilinear;
                dirty = true;
            }

            if (importer.maxTextureSize < 1024)
            {
                importer.maxTextureSize = 1024;
                dirty = true;
            }

            if (importer.textureCompression != TextureImporterCompression.Uncompressed)
            {
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                dirty = true;
            }

            if (importer.isReadable)
            {
                importer.isReadable = false;
                dirty = true;
            }

            if (importer.alphaSource != targetAlphaSource)
            {
                importer.alphaSource = targetAlphaSource;
                dirty = true;
            }

            if (importer.alphaIsTransparency != targetAlphaIsTransparency)
            {
                importer.alphaIsTransparency = targetAlphaIsTransparency;
                dirty = true;
            }

            if (dirty)
            {
                importer.SaveAndReimport();
            }
        }

        private static Color32[] ReadPngPixelsFromAsset(string assetPath, out int width, out int height)
        {
            if (!TryReadPngPixelsFromAsset(assetPath, out Color32[] pixels, out width, out height, out string error))
            {
                throw new InvalidOperationException($"Failed to read PNG asset '{assetPath}': {error}");
            }

            return pixels;
        }

        private static bool TryReadPngPixelsFromAsset(
            string assetPath,
            out Color32[] pixels,
            out int width,
            out int height,
            out string error)
        {
            pixels = null;
            width = 0;
            height = 0;
            error = null;

            string fullPath = GetAbsoluteProjectPath(assetPath);
            if (!File.Exists(fullPath))
            {
                error = $"File does not exist at '{fullPath}'.";
                return false;
            }

            byte[] bytes = File.ReadAllBytes(fullPath);
            Texture2D temp = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
            try
            {
                if (!ImageConversion.LoadImage(temp, bytes, markNonReadable: false))
                {
                    error = "ImageConversion.LoadImage failed to decode PNG bytes.";
                    return false;
                }

                width = temp.width;
                height = temp.height;
                pixels = temp.GetPixels32();
                return true;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temp);
            }
        }

        private static byte[] EncodePixelsToPng(Color32[] pixels, int width, int height)
        {
            Texture2D temp = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false);
            try
            {
                temp.SetPixels32(pixels);
                temp.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                return ImageConversion.EncodeToPNG(temp);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temp);
            }
        }

        internal static string ResolveGeneratedGradleLauncherResDirectory(string gradleCallbackPath)
        {
            if (string.IsNullOrWhiteSpace(gradleCallbackPath))
            {
                throw new ArgumentException("Gradle callback path must not be empty.", nameof(gradleCallbackPath));
            }

            string normalizedCallback = Path.GetFullPath(gradleCallbackPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!Directory.Exists(normalizedCallback))
            {
                throw new DirectoryNotFoundException($"Gradle callback directory does not exist: '{normalizedCallback}'.");
            }

            string gradleRoot;
            if (string.Equals(Path.GetFileName(normalizedCallback), "unityLibrary", StringComparison.OrdinalIgnoreCase))
            {
                gradleRoot = Path.GetDirectoryName(normalizedCallback);
            }
            else if (Directory.Exists(Path.Combine(normalizedCallback, "launcher"))
                && Directory.Exists(Path.Combine(normalizedCallback, "unityLibrary")))
            {
                gradleRoot = normalizedCallback;
            }
            else
            {
                throw new InvalidOperationException(
                    $"Expected Android Gradle unityLibrary or root directory containing sibling launcher/unityLibrary, got '{normalizedCallback}'.");
            }

            if (string.IsNullOrEmpty(gradleRoot) || !Directory.Exists(gradleRoot))
            {
                throw new InvalidOperationException($"Unable to resolve Gradle project root from '{normalizedCallback}'.");
            }

            string assetsRoot = Path.GetFullPath(Application.dataPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(gradleRoot, assetsRoot, StringComparison.OrdinalIgnoreCase)
                || gradleRoot.StartsWith(assetsRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Refusing to modify Android Gradle resources inside Unity Assets directory: '{gradleRoot}'.");
            }

            string launcherMainDir = Path.Combine(gradleRoot, "launcher", "src", "main");
            string launcherManifest = Path.Combine(launcherMainDir, "AndroidManifest.xml");
            string launcherResDir = Path.Combine(launcherMainDir, "res");
            if (!File.Exists(launcherManifest) || !Directory.Exists(launcherResDir))
            {
                throw new DirectoryNotFoundException(
                    $"Expected generated Android launcher module at '{launcherMainDir}' with AndroidManifest.xml and res/.");
            }

            return launcherResDir;
        }

        private static void ReadPngDimensionsFromFile(string fullPath, out int width, out int height)
        {
            byte[] bytes = File.ReadAllBytes(fullPath);
            Texture2D temp = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
            try
            {
                if (!ImageConversion.LoadImage(temp, bytes, markNonReadable: false))
                {
                    throw new InvalidOperationException($"Failed to decode existing fallback icon PNG: '{fullPath}'.");
                }

                width = temp.width;
                height = temp.height;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temp);
            }
        }

        private static void EnsureFolderExists(string assetFolderPath)
        {
            string normalized = assetFolderPath.Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(normalized))
            {
                return;
            }

            string[] parts = normalized.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
        }

        private static string GetAbsoluteProjectPath(string assetPath)
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            return Path.GetFullPath(Path.Combine(projectRoot, assetPath));
        }

        private static string ResolveOutputDirectory()
        {
            string cliValue = GetCommandLineArgValue(OutputDirArg);
            if (!string.IsNullOrWhiteSpace(cliValue))
            {
                return Path.GetFullPath(cliValue);
            }

            return Path.Combine(Path.GetTempPath(), "Pal3AndroidIconInspect");
        }

        private static string ResolveFinalVariant()
        {
            string cliValue = GetCommandLineArgValue(FinalVariantArg);
            if (!string.IsNullOrWhiteSpace(cliValue))
            {
                ValidateVariantName(cliValue);
                return cliValue;
            }

            return GameConstants.AppName;
        }

        private static string GetCommandLineArgValue(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.Ordinal))
                {
                    return args[i + 1];
                }
            }

            return null;
        }

        private static string WriteInspectionJson(
            string outputDirectory,
            string finalVariant,
            AndroidIconValidationReport[] reports,
            string[] previewFiles)
        {
            AndroidIconsFullInspectionReport fullReport = new AndroidIconsFullInspectionReport
            {
                UnityVersion = Application.unityVersion,
                ActiveBuildVariant = GameConstants.AppName,
                FinalAppliedVariant = finalVariant,
                OutputDirectory = outputDirectory,
                VariantReports = reports,
                PreviewFiles = previewFiles,
            };

            string reportPath = Path.Combine(outputDirectory, "android-icons-inspection.json");
            File.WriteAllText(reportPath, JsonUtility.ToJson(fullReport, prettyPrint: true));
            return reportPath;
        }

        private static string FormatValidationFailure(AndroidIconValidationReport report)
        {
            string joined = report?.Errors != null && report.Errors.Length > 0
                ? string.Join("\n - ", report.Errors)
                : "Unknown validation failure.";
            return $"Android icon validation failed for variant '{report?.ExpectedVariant}':\n - {joined}";
        }

        private static void ValidateVariantName(string variant)
        {
            if (!string.Equals(variant, "PAL3", StringComparison.Ordinal)
                && !string.Equals(variant, "PAL3A", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Unsupported game variant: '{variant}'. Expected 'PAL3' or 'PAL3A'.", nameof(variant));
            }
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
            {
                return false;
            }

            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
