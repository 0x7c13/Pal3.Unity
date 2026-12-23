// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Xml.Linq;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEditor.Build;
    using UnityEngine;

    public sealed class AndroidAppIconTests
    {
        private const string ImageBuilderTypeName = "Editor.AndroidAppIconImageBuilder, Assembly-CSharp-Editor";
        private const string PipelineTypeName = "Editor.AndroidAppIconPipeline, Assembly-CSharp-Editor";
        private const string PreprocessorTypeName = "Editor.AndroidAppIconBuildPreprocessor, Assembly-CSharp-Editor";
        private const string GradlePostProcessorTypeName = "Editor.AndroidGradleFallbackIconPostProcessor, Assembly-CSharp-Editor";

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void SourceIconIsAvailableToTheEditorOutsideResources(string variant)
        {
            string assetPath = GetSourceIconAssetPath(variant);
            Assert.That(assetPath, Does.Not.Contain("/Resources/").IgnoreCase);
            Assert.That(AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath), Is.Not.Null, assetPath);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void GeneratedAdaptiveAndRoundPixelsFillViewportWithDeterminismAndSourceFidelity(string variant)
        {
            Type builderType = ResolveRequiredType(ImageBuilderTypeName);
            Color32[] sourcePixels = ReadSourceIconPixels(variant, out int sourceWidth, out int sourceHeight);
            Assert.That(sourceWidth, Is.GreaterThanOrEqualTo(192));
            Assert.That(sourceHeight, Is.EqualTo(sourceWidth));

            Color32 backdrop = InvokeStatic<Color32>(builderType, "GetBackdropColor", variant);
            Assert.That(backdrop.a, Is.EqualTo(255));

            Color32[] bg1 = InvokeStatic<Color32[]>(builderType, "BuildAdaptiveBackgroundPixels", backdrop);
            Color32[] bg2 = InvokeStatic<Color32[]>(builderType, "BuildAdaptiveBackgroundPixels", backdrop);
            Color32[] fg1 = InvokeStatic<Color32[]>(builderType, "BuildAdaptiveForegroundPixels", sourcePixels, sourceWidth, sourceHeight, backdrop);
            Color32[] fg2 = InvokeStatic<Color32[]>(builderType, "BuildAdaptiveForegroundPixels", sourcePixels, sourceWidth, sourceHeight, backdrop);
            Color32[] round1 = InvokeStatic<Color32[]>(builderType, "BuildRoundIconPixels", sourcePixels, sourceWidth, sourceHeight, backdrop);
            Color32[] round2 = InvokeStatic<Color32[]>(builderType, "BuildRoundIconPixels", sourcePixels, sourceWidth, sourceHeight, backdrop);

            Assert.That(fg1, Is.EqualTo(fg2), "Adaptive foreground generation must be deterministic.");
            Assert.That(bg1, Is.EqualTo(bg2), "Adaptive background generation must be deterministic.");
            Assert.That(round1, Is.EqualTo(round2), "Round icon generation must be deterministic.");

            int adaptiveSize = (int)builderType.GetField("AdaptiveCanvasSize", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            int roundSize = (int)builderType.GetField("RoundCanvasSize", BindingFlags.Public | BindingFlags.Static).GetValue(null);

            object adaptiveAnalysis = InvokeStatic<object>(
                builderType,
                "AnalyzeAdaptiveLayers",
                bg1,
                adaptiveSize,
                adaptiveSize,
                fg1,
                adaptiveSize,
                adaptiveSize,
                sourcePixels,
                sourceWidth,
                sourceHeight);

            Assert.That(GetField<bool>(adaptiveAnalysis, "IsValid"), Is.True, $"Adaptive analysis failed for {variant}.");
            Assert.That(GetField<int>(adaptiveAnalysis, "MinBackgroundAlpha"), Is.EqualTo(255));
            int artworkSize = (int)builderType.GetField("AdaptiveArtworkSize", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            Assert.That(GetField<int>(adaptiveAnalysis, "OpaqueForegroundPixels"), Is.EqualTo(artworkSize * artworkSize));
            Assert.That(GetField<int>(adaptiveAnalysis, "TransparentForegroundPixels"), Is.EqualTo(adaptiveSize * adaptiveSize - artworkSize * artworkSize));
            Assert.That(GetField<int>(adaptiveAnalysis, "ClippedCirclePixels"), Is.GreaterThan(0), "The launcher intentionally clips full bleed artwork.");
            Assert.That(GetField<float>(adaptiveAnalysis, "SourceFidelityMeanAbsDiff"), Is.LessThanOrEqualTo(0.01f));

            object roundAnalysis = InvokeStatic<object>(
                builderType,
                "AnalyzeRoundIcon",
                round1,
                roundSize,
                roundSize,
                backdrop,
                sourcePixels,
                sourceWidth,
                sourceHeight);

            Assert.That(GetField<bool>(roundAnalysis, "IsValid"), Is.True, $"Round icon analysis failed for {variant}.");
            Assert.That(GetField<int>(roundAnalysis, "MaxCornerAlpha"), Is.EqualTo(0));
            Assert.That(GetField<int>(roundAnalysis, "MinArtworkAlpha"), Is.EqualTo(255));
            Assert.That(GetField<int>(roundAnalysis, "OutsideDiscPixels"), Is.EqualTo(0));
            Assert.That(GetField<float>(roundAnalysis, "SourceFidelityMeanAbsDiff"), Is.LessThanOrEqualTo(0.01f));
        }

        [Test]
        public void TransparentSourcesAndNormalizedRoundCornersRemainValid()
        {
            Type builder = ResolveRequiredType(ImageBuilderTypeName);
            Color32 backdrop = new Color32(9, 36, 66, 255);
            Color32[] source = Enumerable.Repeat(new Color32(240, 180, 90, 128), 64).ToArray();
            source[0] = new Color32(255, 255, 255, 255);
            source[27] = new Color32(123, 45, 67, 0);
            Color32[] bg = InvokeStatic<Color32[]>(builder, "BuildAdaptiveBackgroundPixels", backdrop);
            Color32[] fg = InvokeStatic<Color32[]>(builder, "BuildAdaptiveForegroundPixels", source, 8, 8, backdrop);
            object adaptive = InvokeStatic<object>(builder, "AnalyzeAdaptiveLayers", bg, 432, 432, fg, 432, 432, source, 8, 8);
            Assert.That(GetField<bool>(adaptive, "IsValid"), Is.True);

            Color32[] round = InvokeStatic<Color32[]>(builder, "BuildRoundIconPixels", source, 8, 8, backdrop);
            for (int i = 0; i < round.Length; i++)
            {
                if (round[i].a == 0)
                {
                    round[i] = new Color32(0, 0, 0, 0);
                }
            }

            object analysis = InvokeStatic<object>(builder, "AnalyzeRoundIcon", round, 192, 192, backdrop, source, 8, 8);
            Assert.That(GetField<bool>(analysis, "IsValid"), Is.True);
            round[96 * 192 + 96] = new Color32(255, 0, 255, 255);
            object corrupted = InvokeStatic<object>(builder, "AnalyzeRoundIcon", round, 192, 192, backdrop, source, 8, 8);
            Assert.That(GetField<bool>(corrupted, "IsValid"), Is.False);
        }

        [Test]
        public void ForegroundKeepsActualArtworkAndTransparentOverscan()
        {
            Type builder = ResolveRequiredType(ImageBuilderTypeName);
            int size = (int)builder.GetField("AdaptiveArtworkSize", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            int offset = (432 - size) / 2;
            Color32[] source = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    source[y * size + x] = new Color32((byte)(x * 255 / (size - 1)), (byte)(y * 255 / (size - 1)), 80, 255);
                }
            }

            Color32[] fg = InvokeStatic<Color32[]>(builder, "BuildAdaptiveForegroundPixels", source, size, size, new Color32(9, 36, 66, 255));
            for (int y = 0; y < 432; y++)
            {
                for (int x = 0; x < 432; x++)
                {
                    if (x >= offset && x < offset + size && y >= offset && y < offset + size)
                    {
                        Assert.That(fg[y * 432 + x], Is.EqualTo(source[(y - offset) * size + x - offset]));
                    }
                    else
                    {
                        Assert.That(fg[y * 432 + x].a, Is.Zero);
                    }
                }
            }
        }

        [Test]
        public void VariantIsolationRejectsCrossVariantForegroundAndRoundAssets()
        {
            Type builderType = ResolveRequiredType(ImageBuilderTypeName);
            Color32[] pal3Source = ReadSourceIconPixels("PAL3", out int pal3W, out int pal3H);
            Color32[] pal3aSource = ReadSourceIconPixels("PAL3A", out int pal3aW, out int pal3aH);

            Color32 pal3Backdrop = InvokeStatic<Color32>(builderType, "GetBackdropColor", "PAL3");
            Color32 pal3aBackdrop = InvokeStatic<Color32>(builderType, "GetBackdropColor", "PAL3A");
            Assert.That(pal3Backdrop, Is.Not.EqualTo(pal3aBackdrop));

            Color32[] pal3Bg = InvokeStatic<Color32[]>(builderType, "BuildAdaptiveBackgroundPixels", pal3Backdrop);
            Color32[] pal3aFg = InvokeStatic<Color32[]>(builderType, "BuildAdaptiveForegroundPixels", pal3aSource, pal3aW, pal3aH, pal3aBackdrop);
            Color32[] pal3Round = InvokeStatic<Color32[]>(builderType, "BuildRoundIconPixels", pal3Source, pal3W, pal3H, pal3Backdrop);

            int adaptiveSize = (int)builderType.GetField("AdaptiveCanvasSize", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            int roundSize = (int)builderType.GetField("RoundCanvasSize", BindingFlags.Public | BindingFlags.Static).GetValue(null);

            object mismatchedAdaptive = InvokeStatic<object>(
                builderType,
                "AnalyzeAdaptiveLayers",
                pal3Bg,
                adaptiveSize,
                adaptiveSize,
                pal3aFg,
                adaptiveSize,
                adaptiveSize,
                pal3Source,
                pal3W,
                pal3H);

            Assert.That(GetField<bool>(mismatchedAdaptive, "IsValid"), Is.False);
            Assert.That(GetField<float>(mismatchedAdaptive, "SourceFidelityMeanAbsDiff"), Is.GreaterThan(10f));

            object mismatchedRound = InvokeStatic<object>(
                builderType,
                "AnalyzeRoundIcon",
                pal3Round,
                roundSize,
                roundSize,
                pal3Backdrop,
                pal3aSource,
                pal3aW,
                pal3aH);

            Assert.That(GetField<bool>(mismatchedRound, "IsValid"), Is.False);
            Assert.That(GetField<float>(mismatchedRound, "SourceFidelityMeanAbsDiff"), Is.GreaterThan(10f));
        }

        [Test]
        public void FullBleedAnalysisRejectsInsetForegroundBlankForegroundAndTransparentBackground()
        {
            Type builderType = ResolveRequiredType(ImageBuilderTypeName);
            int size = (int)builderType.GetField("AdaptiveCanvasSize", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            Color32[] validBg = InvokeStatic<Color32[]>(builderType, "BuildAdaptiveBackgroundPixels", new Color32(9, 36, 66, 255));

            // An inset square must be rejected even when it extends beyond the old safe circle.
            Color32[] oversizedFg = new Color32[size * size];
            int offset = (size - 220) / 2;
            for (int y = offset; y < offset + 220; y++)
            {
                for (int x = offset; x < offset + 220; x++)
                {
                    oversizedFg[y * size + x] = new Color32(255, 255, 255, 255);
                }
            }

            object oversizedAnalysis = InvokeStatic<object>(
                builderType,
                "AnalyzeAdaptiveLayers",
                validBg,
                size,
                size,
                oversizedFg,
                size,
                size,
                null,
                0,
                0);

            Assert.That(GetField<bool>(oversizedAnalysis, "IsValid"), Is.False);
            Assert.That(GetField<int>(oversizedAnalysis, "OutsideSafeCirclePixels"), Is.GreaterThan(0));
            Assert.That(GetField<int>(oversizedAnalysis, "ClippedCirclePixels"), Is.GreaterThan(0));

            // Completely transparent foreground must be rejected.
            Color32[] blankFg = new Color32[size * size];
            object blankAnalysis = InvokeStatic<object>(
                builderType,
                "AnalyzeAdaptiveLayers",
                validBg,
                size,
                size,
                blankFg,
                size,
                size,
                null,
                0,
                0);

            Assert.That(GetField<bool>(blankAnalysis, "IsValid"), Is.False);
            Assert.That(GetField<int>(blankAnalysis, "OpaqueForegroundPixels"), Is.EqualTo(0));

            // Semi-transparent background must be rejected.
            Color32[] transparentBg = new Color32[size * size];
            for (int i = 0; i < transparentBg.Length; i++)
            {
                transparentBg[i] = new Color32(9, 36, 66, 200);
            }

            Color32[] pal3Source = ReadSourceIconPixels("PAL3", out int pal3W, out int pal3H);
            Color32[] validFg = InvokeStatic<Color32[]>(builderType, "BuildAdaptiveForegroundPixels", pal3Source, pal3W, pal3H, new Color32(9, 36, 66, 255));
            object transparentBgAnalysis = InvokeStatic<object>(
                builderType,
                "AnalyzeAdaptiveLayers",
                transparentBg,
                size,
                size,
                validFg,
                size,
                size,
                null,
                0,
                0);

            Assert.That(GetField<bool>(transparentBgAnalysis, "IsValid"), Is.False);
            Assert.That(GetField<int>(transparentBgAnalysis, "MinBackgroundAlpha"), Is.EqualTo(200));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void AfterPreviewSheetRendersAllLauncherMasksWithoutError(string variant)
        {
            Type builderType = ResolveRequiredType(ImageBuilderTypeName);
            Color32[] sourcePixels = ReadSourceIconPixels(variant, out int sourceW, out int sourceH);
            Color32 backdrop = InvokeStatic<Color32>(builderType, "GetBackdropColor", variant);
            Color32[] bg = InvokeStatic<Color32[]>(builderType, "BuildAdaptiveBackgroundPixels", backdrop);
            Color32[] fg = InvokeStatic<Color32[]>(builderType, "BuildAdaptiveForegroundPixels", sourcePixels, sourceW, sourceH, backdrop);
            Color32[] round = InvokeStatic<Color32[]>(builderType, "BuildRoundIconPixels", sourcePixels, sourceW, sourceH, backdrop);

            int adaptiveSize = (int)builderType.GetField("AdaptiveCanvasSize", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            int roundSize = (int)builderType.GetField("RoundCanvasSize", BindingFlags.Public | BindingFlags.Static).GetValue(null);

            MethodInfo renderMethod = builderType.GetMethod("RenderAfterPreviewSheet", BindingFlags.Public | BindingFlags.Static);
            Assert.That(renderMethod, Is.Not.Null);

            object[] args =
            {
                variant,
                sourcePixels,
                sourceW,
                sourceH,
                round,
                roundSize,
                roundSize,
                bg,
                adaptiveSize,
                adaptiveSize,
                fg,
                adaptiveSize,
                adaptiveSize,
                0,
                0,
            };

            Color32[] sheet = (Color32[])renderMethod.Invoke(null, args);
            int outW = (int)args[13];
            int outH = (int)args[14];

            Assert.That(outW, Is.GreaterThan(1000));
            Assert.That(outH, Is.GreaterThan(400));
            Assert.That(sheet.Length, Is.EqualTo(outW * outH));
            Assert.That(sheet.Any(p => p.r != sheet[0].r || p.g != sheet[0].g || p.b != sheet[0].b), Is.True);
        }

        [Test]
        public void ApplyAndValidateAndroidPlatformIconsCoversBothVariantsAndCatchesMissingForeground()
        {
            Type pipelineType = ResolveRequiredType(PipelineTypeName);
            PlatformIconKind[] supportedKinds = InvokeStatic<PlatformIconKind[]>(pipelineType, "GetSupportedAndroidIconKinds");
            MethodInfo tryGetKinds = pipelineType.GetMethod("TryGetSupportedAndroidIconKinds", BindingFlags.Public | BindingFlags.Static);
            Assert.That(tryGetKinds, Is.Not.Null);

            object[] kindArgs = { false, default(PlatformIconKind), false, default(PlatformIconKind), default(PlatformIconKind), null };
            bool hasAndroidKinds = (bool)tryGetKinds.Invoke(null, kindArgs);
            Assert.That(hasAndroidKinds, Is.True, $"Expected supported Android Adaptive PlatformIconKind: {kindArgs[5]}");
            Assert.That(supportedKinds, Is.Not.Empty, "Expected Unity Android supported icon kinds to be non-empty.");

            PlatformIconKind adaptiveKind = (PlatformIconKind)kindArgs[4];
            List<(PlatformIconKind Kind, Texture2D[][] Snapshot)> snapshots = new List<(PlatformIconKind, Texture2D[][])>();
            foreach (PlatformIconKind supportedKind in supportedKinds)
            {
                snapshots.Add((supportedKind, SnapshotPlatformIcons(supportedKind)));
            }

            try
            {
                // Apply & validate PAL3A
                bool appliedPal3A = InvokeStatic<bool>(pipelineType, "ApplyAndroidIconsForVariant", "PAL3A", true);
                Assert.That(appliedPal3A, Is.True);

                Assert.That(InvokeValidate(pipelineType, "PAL3A", out object pal3aReport), Is.True, FormatErrors(pal3aReport));
                Assert.That(InvokeValidate(pipelineType, "PAL3", out object wrongVariantReport), Is.False);
                Assert.That(GetField<string[]>(wrongVariantReport, "Errors"), Is.Not.Empty);
                AssertCompleteSixAdaptiveSlots(adaptiveKind, "PAL3A");

                // Simulate the exact shipped 0.82 bug: Adaptive layer 1 (Foreground) set to null.
                PlatformIcon[] corruptedAdaptive = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, adaptiveKind);
                Assert.That(corruptedAdaptive.Length, Is.EqualTo(6));
                Texture2D[] corruptedLayers = corruptedAdaptive[0].GetTextures();
                corruptedLayers[1] = null;
                corruptedAdaptive[0].SetTextures(corruptedLayers);
                PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, adaptiveKind, corruptedAdaptive);

                Assert.That(InvokeValidate(pipelineType, "PAL3A", out object missingFgReport), Is.False);
                string[] missingFgErrors = GetField<string[]>(missingFgReport, "Errors");
                Assert.That(missingFgErrors.Any(e => e.Contains("layer 1 is null")), Is.True, string.Join("\n", missingFgErrors));

                // Apply & validate PAL3
                bool appliedPal3 = InvokeStatic<bool>(pipelineType, "ApplyAndroidIconsForVariant", "PAL3", true);
                Assert.That(appliedPal3, Is.True);

                Assert.That(InvokeValidate(pipelineType, "PAL3", out object pal3Report), Is.True, FormatErrors(pal3Report));
                Assert.That(InvokeValidate(pipelineType, "PAL3A", out _), Is.False);
                AssertCompleteSixAdaptiveSlots(adaptiveKind, "PAL3");
            }
            finally
            {
                foreach ((PlatformIconKind kind, Texture2D[][] snapshot) in snapshots)
                {
                    RestorePlatformIcons(kind, snapshot);
                }
            }
        }

        private static void AssertCompleteSixAdaptiveSlots(PlatformIconKind adaptiveKind, string variant)
        {
            int[] expectedSizes = { 432, 324, 216, 162, 108, 81 };
            string expectedBgPath = $"Assets/Settings/AndroidIcons/android-icon-{variant}-adaptive-bg.png";
            string expectedFgPath = $"Assets/Settings/AndroidIcons/android-icon-{variant}-adaptive-fg.png";

            PlatformIcon[] slots = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, adaptiveKind);
            Assert.That(slots.Length, Is.EqualTo(expectedSizes.Length), "Expected 6 Android Adaptive icon slots.");
            Assert.That(slots.Select(s => s.width).ToArray(), Is.EquivalentTo(expectedSizes));

            foreach (PlatformIcon slot in slots)
            {
                Assert.That(slot.height, Is.EqualTo(slot.width));
                Assert.That(slot.minLayerCount, Is.LessThanOrEqualTo(3));
                Assert.That(slot.maxLayerCount, Is.GreaterThanOrEqualTo(2));

                Texture2D[] layers = slot.GetTextures();
                Assert.That(layers.Length, Is.EqualTo(Math.Max(2, slot.minLayerCount)),
                    $"Slot {slot.width}x{slot.height} must include its supported adaptive layers.");
                if (layers.Length == 3)
                {
                    Assert.That(layers[2], Is.Null, "The optional monochrome layer must remain unset.");
                }
                Assert.That(layers[0], Is.Not.Null, $"Slot {slot.width}x{slot.height} background layer must not be null.");
                Assert.That(layers[1], Is.Not.Null, $"Slot {slot.width}x{slot.height} foreground layer must not be null.");
                Assert.That(layers[0], Is.Not.SameAs(layers[1]), "Adaptive background and foreground layers must be distinct.");
                Assert.That(AssetDatabase.GetAssetPath(layers[0]), Is.EqualTo(expectedBgPath));
                Assert.That(AssetDatabase.GetAssetPath(layers[1]), Is.EqualTo(expectedFgPath));
            }
        }

        [Test]
        public void BuildPreprocessorImplementsPreprocessBuildAndHandlesNullReportSafely()
        {
            Type preprocessorType = ResolveRequiredType(PreprocessorTypeName);
            Assert.That(typeof(IPreprocessBuildWithReport).IsAssignableFrom(preprocessorType), Is.True);
            IPreprocessBuildWithReport preprocessor = (IPreprocessBuildWithReport)Activator.CreateInstance(preprocessorType);
            Assert.DoesNotThrow(() => preprocessor.OnPreprocessBuild(null));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void GradleFallbackPostProcessorReplacesRasterAppIconForVariantAndPreservesAdaptiveResources(string variant)
        {
            Type builderType = ResolveRequiredType(ImageBuilderTypeName);
            Type pipelineType = ResolveRequiredType(PipelineTypeName);
            string otherVariant = string.Equals(variant, "PAL3", StringComparison.Ordinal) ? "PAL3A" : "PAL3";

            string tempRoot = Path.Combine(Path.GetTempPath(), "Pal3GradleIconTest-" + Guid.NewGuid().ToString("N"));
            try
            {
                string unityLibraryDir = Path.Combine(tempRoot, "unityLibrary");
                string launcherMainDir = Path.Combine(tempRoot, "launcher", "src", "main");
                string manifestPath = Path.Combine(launcherMainDir, "AndroidManifest.xml");
                string anydpiDir = Path.Combine(launcherMainDir, "res", "mipmap-anydpi-v26");
                string mdpiDir = Path.Combine(launcherMainDir, "res", "mipmap-mdpi");
                string xxxhdpiDir = Path.Combine(launcherMainDir, "res", "mipmap-xxxhdpi");

                Directory.CreateDirectory(unityLibraryDir);
                Directory.CreateDirectory(anydpiDir);
                Directory.CreateDirectory(mdpiDir);
                Directory.CreateDirectory(xxxhdpiDir);

                const string manifestXml = "<manifest><application android:icon=\"@mipmap/app_icon\" /></manifest>";
                const string adaptiveXml = "<adaptive-icon><background android:drawable=\"@mipmap/ic_launcher_background\"/><foreground android:drawable=\"@mipmap/ic_launcher_foreground\"/></adaptive-icon>";
                File.WriteAllText(manifestPath, manifestXml);

                string adaptiveXmlPath = Path.Combine(anydpiDir, "app_icon.xml");
                File.WriteAllText(adaptiveXmlPath, adaptiveXml);

                // Write a stock white 96x96 placeholder to simulate Unity's default mipmap-mdpi/app_icon.png.
                string fallbackIconPath = Path.Combine(mdpiDir, "app_icon.png");
                byte[] whitePlaceholderPng = CreateSolidPngBytes(96, 96, new Color32(255, 255, 255, 255));
                File.WriteAllBytes(fallbackIconPath, whitePlaceholderPng);

                // Write sentinel adaptive layer PNGs that must remain byte-for-byte untouched.
                byte[] sentinelBg = CreateSolidPngBytes(16, 16, new Color32(11, 22, 33, 255));
                byte[] sentinelFg = CreateSolidPngBytes(16, 16, new Color32(44, 55, 66, 255));
                string mdpiBgPath = Path.Combine(mdpiDir, "ic_launcher_background.png");
                string mdpiFgPath = Path.Combine(mdpiDir, "ic_launcher_foreground.png");
                string xxxhdpiBgPath = Path.Combine(xxxhdpiDir, "ic_launcher_background.png");
                string xxxhdpiFgPath = Path.Combine(xxxhdpiDir, "ic_launcher_foreground.png");
                File.WriteAllBytes(mdpiBgPath, sentinelBg);
                File.WriteAllBytes(mdpiFgPath, sentinelFg);
                File.WriteAllBytes(xxxhdpiBgPath, sentinelBg);
                File.WriteAllBytes(xxxhdpiFgPath, sentinelFg);

                int replacedCount = InvokeStatic<int>(pipelineType, "ReplaceGradleFallbackAppIcons", unityLibraryDir, variant);
                Assert.That(replacedCount, Is.EqualTo(1));

                // Adaptive XML, manifest, and adaptive layer PNGs must be preserved byte-for-byte.
                Assert.That(File.ReadAllText(manifestPath), Is.EqualTo(manifestXml));
                Assert.That(File.ReadAllText(adaptiveXmlPath), Is.EqualTo(adaptiveXml));
                Assert.That(File.ReadAllBytes(mdpiBgPath), Is.EqualTo(sentinelBg));
                Assert.That(File.ReadAllBytes(mdpiFgPath), Is.EqualTo(sentinelFg));
                Assert.That(File.ReadAllBytes(xxxhdpiBgPath), Is.EqualTo(sentinelBg));
                Assert.That(File.ReadAllBytes(xxxhdpiFgPath), Is.EqualTo(sentinelFg));

                // Fallback mipmap-mdpi/app_icon.png must keep 96x96 dimensions and match resampled variant source art.
                Color32[] actualPixels = ReadPngFilePixels(fallbackIconPath, out int actualW, out int actualH);
                Assert.That(actualW, Is.EqualTo(96));
                Assert.That(actualH, Is.EqualTo(96));

                Color32[] expectedSource = ReadSourceIconPixels(variant, out int srcW, out int srcH);
                Color32[] expectedResized = InvokeStatic<Color32[]>(builderType, "ResampleArea", expectedSource, srcW, srcH, 96, 96);
                Assert.That(actualPixels, Is.EqualTo(expectedResized), $"Fallback app_icon.png must match resampled {variant} original art.");

                Color32[] otherSource = ReadSourceIconPixels(otherVariant, out int otherW, out int otherH);
                Color32[] otherResized = InvokeStatic<Color32[]>(builderType, "ResampleArea", otherSource, otherW, otherH, 96, 96);
                Assert.That(actualPixels, Is.Not.EqualTo(otherResized), $"Fallback app_icon.png must not match {otherVariant} art.");
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        [Test]
        public void GradlePostProcessorSetsLauncherNameForActiveGame()
        {
            string root = Path.Combine(Path.GetTempPath(), "Pal3Launcher-" + Guid.NewGuid().ToString("N"));
            try
            {
                string library = Directory.CreateDirectory(Path.Combine(root, "unityLibrary")).FullName;
                string main = Path.Combine(root, "launcher", "src", "main");
                string values = Directory.CreateDirectory(Path.Combine(main, "res", "values")).FullName;
                string icons = Directory.CreateDirectory(Path.Combine(main, "res", "mipmap-mdpi")).FullName;
                File.WriteAllText(Path.Combine(main, "AndroidManifest.xml"), "<manifest/>");
                File.WriteAllBytes(Path.Combine(icons, "app_icon.png"), CreateSolidPngBytes(48, 48, Color.white));
                string path = Path.Combine(values, "strings.xml");
                File.WriteAllText(path, "<resources><string name='other'>keep</string><string name='app_name'>PAL3</string></resources>");

                var processor = (UnityEditor.Android.IPostGenerateGradleAndroidProject)Activator.CreateInstance(ResolveRequiredType(GradlePostProcessorTypeName));
                processor.OnPostGenerateGradleAndroidProject(library);

                var strings = XDocument.Load(path).Root.Elements("string").ToDictionary(entry => (string)entry.Attribute("name"), entry => entry.Value);
                Assert.That(strings["other"], Is.EqualTo("keep"));
                Assert.That(strings["app_name"], Is.EqualTo(Constants.GameConstants.AppNameCNShort));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void GradleFallbackPostProcessorImplementsHookAndRejectsInvalidCallbackPaths()
        {
            Type postProcessorType = ResolveRequiredType(GradlePostProcessorTypeName);
            Assert.That(typeof(UnityEditor.Android.IPostGenerateGradleAndroidProject).IsAssignableFrom(postProcessorType), Is.True);

            Type pipelineType = ResolveRequiredType(PipelineTypeName);
            MethodInfo replaceMethod = pipelineType.GetMethod("ReplaceGradleFallbackAppIcons", BindingFlags.Public | BindingFlags.Static);
            Assert.That(replaceMethod, Is.Not.Null);

            // Must refuse Unity Assets directory and unrelated directories without sibling launcher/unityLibrary.
            TargetInvocationException assetsEx = Assert.Throws<TargetInvocationException>(
                () => replaceMethod.Invoke(null, new object[] { Application.dataPath, "PAL3" }));
            Assert.That(assetsEx.InnerException, Is.InstanceOf<InvalidOperationException>());

            string emptyDir = Path.Combine(Path.GetTempPath(), "Pal3InvalidGradle-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(emptyDir);
            try
            {
                TargetInvocationException invalidEx = Assert.Throws<TargetInvocationException>(
                    () => replaceMethod.Invoke(null, new object[] { emptyDir, "PAL3" }));
                Assert.That(invalidEx.InnerException, Is.InstanceOf<InvalidOperationException>());
            }
            finally
            {
                if (Directory.Exists(emptyDir))
                {
                    Directory.Delete(emptyDir, recursive: true);
                }
            }
        }

        private static byte[] CreateSolidPngBytes(int width, int height, Color32 color)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false);
            try
            {
                Color32[] pixels = new Color32[width * height];
                for (int i = 0; i < pixels.Length; i++)
                {
                    pixels[i] = color;
                }

                tex.SetPixels32(pixels);
                tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                return ImageConversion.EncodeToPNG(tex);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private static Color32[] ReadPngFilePixels(string fullPath, out int width, out int height)
        {
            Assert.That(File.Exists(fullPath), Is.True, $"Expected PNG file: {fullPath}");
            byte[] bytes = File.ReadAllBytes(fullPath);
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
            try
            {
                Assert.That(ImageConversion.LoadImage(tex, bytes, markNonReadable: false), Is.True);
                width = tex.width;
                height = tex.height;
                return tex.GetPixels32();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private static Texture2D[][] SnapshotPlatformIcons(PlatformIconKind kind)
        {
            PlatformIcon[] icons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, kind);
            return icons.Select(icon => icon.GetTextures() ?? Array.Empty<Texture2D>()).ToArray();
        }

        private static void RestorePlatformIcons(PlatformIconKind kind, Texture2D[][] snapshot)
        {
            PlatformIcon[] icons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, kind);
            int count = Math.Min(icons.Length, snapshot.Length);
            for (int i = 0; i < count; i++)
            {
                icons[i].SetTextures(snapshot[i]);
            }

            PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, kind, icons);
        }

        private static bool InvokeValidate(Type pipelineType, string variant, out object report)
        {
            MethodInfo method = pipelineType.GetMethod("ValidateAndroidIconsForVariant", BindingFlags.Public | BindingFlags.Static);
            Assert.That(method, Is.Not.Null);
            object[] args = { variant, null, false };
            bool result = (bool)method.Invoke(null, args);
            report = args[1];
            return result;
        }

        private static string FormatErrors(object report)
        {
            string[] errors = GetField<string[]>(report, "Errors");
            return errors != null && errors.Length > 0 ? string.Join("\n", errors) : string.Empty;
        }

        private static string GetSourceIconAssetPath(string variant)
        {
            return InvokeStatic<string>(ResolveRequiredType(PipelineTypeName), "GetSourceIconAssetPath", variant);
        }

        private static Color32[] ReadSourceIconPixels(string variant, out int width, out int height)
        {
            string path = Path.Combine(Application.dataPath, "..", GetSourceIconAssetPath(variant));
            return ReadPngFilePixels(path, out width, out height);
        }

        private static Type ResolveRequiredType(string assemblyQualifiedName)
        {
            Type resolved = Type.GetType(assemblyQualifiedName);
            Assert.That(resolved, Is.Not.Null, $"Expected type '{assemblyQualifiedName}' to be compiled.");
            return resolved;
        }

        private static T InvokeStatic<T>(Type type, string methodName, params object[] args)
        {
            MethodInfo method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
            Assert.That(method, Is.Not.Null, $"Expected static method {type.FullName}.{methodName}.");
            return (T)method.Invoke(null, args);
        }

        private static T GetField<T>(object instance, string fieldName)
        {
            Assert.That(instance, Is.Not.Null);
            FieldInfo field = instance.GetType().GetField(fieldName, BindingFlags.Public | BindingFlags.Instance);
            Assert.That(field, Is.Not.Null, $"Expected field {instance.GetType().FullName}.{fieldName}.");
            return (T)field.GetValue(instance);
        }
    }
}
