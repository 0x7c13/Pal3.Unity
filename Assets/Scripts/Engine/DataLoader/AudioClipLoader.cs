// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.DataLoader
{
    using System;
    using System.Collections;
    using System.IO;
    using Logging;
    using UnityEngine;
    using UnityEngine.Networking;

    public static class AudioClipLoader
    {
#if UNITY_EDITOR
        internal static readonly bool SilentBatchMode = Application.isBatchMode &&
            Array.Exists(Environment.GetCommandLineArgs(), arg => string.Equals(arg, "-noaudio", StringComparison.OrdinalIgnoreCase));
#else
        internal const bool SilentBatchMode = false;
#endif

        /// <summary>
        /// Load Unity AudioClip from file.
        /// </summary>
        /// <param name="filePath">Audio file path</param>
        /// <param name="audioType">Audio type</param>
        /// <param name="streamAudio">Stream from disk. PCM effects are decoded in blocks for sharing.</param>
        /// <param name="onLoaded">AudioClip callback invoker when loaded</param>
        /// <returns>IEnumerator</returns>
        public static IEnumerator LoadAudioClipAsync(string filePath,
            AudioType audioType,
            bool streamAudio,
            Action<AudioClip> onLoaded)
        {
            if (audioType == AudioType.WAV && streamAudio)
            {
                using var wave = new WaveClipLoader(() => File.OpenRead(filePath));
                while (true)
                {
                    try
                    {
                        if (wave.TryLoad(out AudioClip clip))
                        {
                            onLoaded?.Invoke(clip);
                            yield break;
                        }
                    }
                    catch (Exception error)
                    {
                        EngineLogger.LogError($"Failed to load {filePath}: {error.Message}");
                        yield break;
                    }
                    yield return null;
                }
            }

            string url = new Uri(Path.GetFullPath(filePath)).AbsoluteUri;
            using UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(url, audioType);
            // Unity snapshots the load mode when the request starts.
            ((DownloadHandlerAudioClip)request.downloadHandler).streamAudio = streamAudio;
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                EngineLogger.LogError($"Failed to load {url} with error: {request.error}");
                yield break; // Skip loading
            }

            try
            {
                AudioClip audioClip = DownloadHandlerAudioClip.GetContent(request);
                onLoaded?.Invoke(audioClip);
            }
            catch (Exception ex)
            {
                EngineLogger.LogException(ex);
            }
        }
    }
}
