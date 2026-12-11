// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Editor
{
    using System.Collections.Generic;
    using Pal3.Game.Settings;
    using Pal3.Game.Rendering;
    using System.Linq;
    using UnityEngine;
    using UnityEditor;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;

    public static class UpscalingBuildConfiguration
    {
        public static void Configure()
        {
            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Rendering/Pal3 URP.asset");
            var serialized = new SerializedObject(asset);
            serialized.FindProperty("m_ScalingMode").intValue = 1;
            var priority = serialized.FindProperty("m_UpscalerPriority");
            var ids = new List<string> { "unity.bilinear" };
            foreach (UpscalingMethod method in UpscalingPolicy.Methods)
            {
                if (method is UpscalingMethod.Automatic or UpscalingMethod.Native or UpscalingMethod.Basic)
                    continue;
                ids.Add(UpscalingPolicy.Id(method));
            }
            priority.arraySize = ids.Count;
            for (int i = 0; i < ids.Count; i++)
            {
                var entry = priority.GetArrayElementAtIndex(i);
                entry.FindPropertyRelative("upscalerId").stringValue = ids[i];
                entry.FindPropertyRelative("upscalerName").stringValue = ids[i];
            }
            serialized.FindProperty("m_OpaqueDownsampling").intValue = 0;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            UpscalerOptions.ValidateSerializedUpscalerOptionReferencesWithinRPAsset(asset,
                serialized.FindProperty("m_UpscalerOptions"), ids);
            serialized.ApplyModifiedPropertiesWithoutUndo();
            foreach (var option in asset.upscalerOptions)
                if (option != null)
                {
                    option.resolutionMode = UpscalerResolutionMode.CustomScaling;
                    var settings = new SerializedObject(option);
                    settings.FindProperty("m_EnableReactiveMaskPass").boolValue = true;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(option);
                }
            asset.supportsCameraOpaqueTexture = true;
            EditorUtility.SetDirty(asset);
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>("Assets/Rendering/Pal3 Forward+ Renderer.asset");
            if (!renderer.rendererFeatures.OfType<UpscalingMetricsFeature>().Any())
            {
                var feature = ScriptableObject.CreateInstance<UpscalingMetricsFeature>();
                feature.name = "Upscaling Metrics";
                AssetDatabase.AddObjectToAsset(feature, renderer);
                renderer.rendererFeatures.Add(feature);
                EditorUtility.SetDirty(renderer);
            }
            var rendererSettings = new SerializedObject(renderer);
            var featureMap = rendererSettings.FindProperty("m_RendererFeatureMap");
            featureMap.arraySize = renderer.rendererFeatures.Count;
            for (int i = 0; i < renderer.rendererFeatures.Count; i++)
            {
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(renderer.rendererFeatures[i], out string _, out long localId);
                featureMap.GetArrayElementAtIndex(i).longValue = localId;
            }
            rendererSettings.ApplyModifiedPropertiesWithoutUndo();
            renderer.SetDirty();
            EditorUtility.SetDirty(renderer);
            AssetDatabase.SaveAssets();
        }
    }
}
