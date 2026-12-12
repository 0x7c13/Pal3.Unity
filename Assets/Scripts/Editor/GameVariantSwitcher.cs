// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Editor
{
    using System;
    using System.Linq;
    using Pal3.Game.Constants;
    using UnityEditor;
    using UnityEditor.Build;
    using UnityEngine;

    public static class GameVariantSwitcher
    {
        #if PAL3
        [MenuItem("PAL3/Switch Variant/PAL3", priority = 1)]
        #elif PAL3A
        [MenuItem("PAL3A/Switch Variant/PAL3", priority = 1)]
        #endif
        public static void SwitchToPal3()
        {
            SymbolsHelper.RemoveSymbol("PAL3A");
            SymbolsHelper.AddSymbol("PAL3");
            ApplyPlayerSettingsForVariant("PAL3");
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[{nameof(GameVariantSwitcher)}] Switched to PAL3");
        }

        #if PAL3
        [MenuItem("PAL3/Switch Variant/PAL3", true)]
        #elif PAL3A
        [MenuItem("PAL3A/Switch Variant/PAL3", true)]
        #endif
        public static bool ValidateSwitchToPal3()
        {
            return !SymbolsHelper.IsSymbolDefined("PAL3");
        }

        #if PAL3
        [MenuItem("PAL3/Switch Variant/PAL3A", priority = 1)]
        #elif PAL3A
        [MenuItem("PAL3A/Switch Variant/PAL3A", priority = 1)]
        #endif
        public static void SwitchToPal3A()
        {
            SymbolsHelper.RemoveSymbol("PAL3");
            SymbolsHelper.AddSymbol("PAL3A");
            ApplyPlayerSettingsForVariant("PAL3A");
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[{nameof(GameVariantSwitcher)}] Switched to PAL3A");
        }

        #if PAL3
        [MenuItem("PAL3/Switch Variant/PAL3A", true)]
        #elif PAL3A
        [MenuItem("PAL3A/Switch Variant/PAL3A", true)]
        #endif
        public static bool ValidateSwitchToPal3A()
        {
            return !SymbolsHelper.IsSymbolDefined("PAL3A");
        }

        private static void ApplyPlayerSettingsForVariant(string appName)
        {
            PlayerSettings.productName = appName;
            PlayerSettings.companyName = GameConstants.CompanyName;

            string gameIconPath = AndroidAppIconPipeline.GetSourceIconAssetPath(appName);
            Texture2D gameIcon = AssetDatabase.LoadAssetAtPath<Texture2D>(gameIconPath);
            if (gameIcon == null) throw new Exception($"Game icon not found: {gameIconPath}");

            // Set app icons for all supported build targets
            foreach (NamedBuildTarget target in SymbolsHelper.GetAllSupportedBuildTargets())
            {
                PlayerSettings.SetApplicationIdentifier(target,
                    $"{GameConstants.AppIdentifierPrefix}.{appName}");

                // Set app icon (Android is configured via supported PlatformIcons below to preserve Adaptive layers)
                if (target != NamedBuildTarget.Android)
                {
                    PlayerSettings.SetIcons(target,
                        Enumerable.Repeat(gameIcon,
                            PlayerSettings.GetIconSizes(target, IconKind.Application).Length).ToArray(),
                        IconKind.Application);
                }

                // Set settings icon
                PlayerSettings.SetIcons(target,
                    Enumerable.Repeat(gameIcon,
                        PlayerSettings.GetIconSizes(target, IconKind.Settings).Length).ToArray(),
                    IconKind.Settings);

                // Set notification icon
                PlayerSettings.SetIcons(target,
                    Enumerable.Repeat(gameIcon,
                        PlayerSettings.GetIconSizes(target, IconKind.Notification).Length).ToArray(),
                    IconKind.Notification);

                // Set iOS store and spotlight icon which are required for store publishing or TestFlight
                if (target == NamedBuildTarget.iOS)
                {
                    PlayerSettings.SetIcons(target,
                        Enumerable.Repeat(gameIcon,
                            PlayerSettings.GetIconSizes(target, IconKind.Store).Length).ToArray(),
                        IconKind.Store);
                    PlayerSettings.SetIcons(target,
                        Enumerable.Repeat(gameIcon,
                            PlayerSettings.GetIconSizes(target, IconKind.Spotlight).Length).ToArray(),
                        IconKind.Spotlight);
                }
            }

            // Set default app icon (I don't know why Unity decided to use NamedBuildTarget.Unknown here but it is what it is)
            {
                PlayerSettings.SetIcons(NamedBuildTarget.Unknown,
                    Enumerable.Repeat(gameIcon,
                        PlayerSettings.GetIconSizes(NamedBuildTarget.Unknown, IconKind.Application).Length).ToArray(),
                    IconKind.Application);
            }

            // Configure Android platform icons using Unity's actually supported kinds (Adaptive Background + Foreground)
            AndroidAppIconPipeline.EnsureGeneratedIconAssetsForAllVariants();
            if (AndroidAppIconPipeline.ApplyAndroidIconsForVariant(appName, requireAndroidModule: false))
            {
                if (!AndroidAppIconPipeline.ValidateAndroidIconsForVariant(
                    appName,
                    out AndroidIconValidationReport report,
                    validateActiveProductIdentity: true))
                {
                    string errors = report?.Errors != null ? string.Join("; ", report.Errors) : "Unknown error";
                    throw new InvalidOperationException($"Android icon validation failed after switching to '{appName}': {errors}");
                }
            }
            else
            {
                PlayerSettings.SetIcons(NamedBuildTarget.Android,
                    Enumerable.Repeat(gameIcon,
                        PlayerSettings.GetIconSizes(NamedBuildTarget.Android, IconKind.Application).Length).ToArray(),
                    IconKind.Application);
            }
        }
    }
}