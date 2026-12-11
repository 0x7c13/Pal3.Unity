// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections;
    using System.Globalization;
    using Constants;
    using Core.Utilities;
    using Engine.Logging;
    using Engine.Utilities;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using UnityEngine;
    using UnityEngine.Networking;

    public static class GithubReleaseVersionFetcher
    {
        public static IEnumerator GetLatestReleaseVersionAsync(string owner, string repo, Action<string> callback)
        {
            string apiUrl = $"https://api.github.com/repos/{owner}/{repo}/releases/latest";
            return GetCachedReleaseVersionAsync(new PlayerPrefsStore(), $"GithubRelease.{owner}/{repo}",
                DateTime.UtcNow, onFetched => FetchReleaseVersionAsync(apiUrl, onFetched), callback);
        }

        internal static IEnumerator GetCachedReleaseVersionAsync(ITransactionalKeyValueStore store, string cacheKey,
            DateTime nowUtc, Func<Action<string>, IEnumerator> fetch, Action<string> callback)
        {
            string versionKey = $"{cacheKey}.Version";
            string attemptKey = $"{cacheKey}.LastAttemptUtc";
            store.TryGet(versionKey, out string cachedVersion);
            store.TryGet(attemptKey, out string lastAttempt);
            string latestVersion = IsVersionTag(cachedVersion) ? cachedVersion : null;

            bool hasLastAttempt = long.TryParse(lastAttempt, NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) &&
                ticks > 0 && ticks <= DateTime.MaxValue.Ticks;
            string attemptTime = nowUtc.Ticks.ToString(CultureInfo.InvariantCulture);

            if (hasLastAttempt && ticks > nowUtc.Ticks)
            {
                // Start a new cooldown on the corrected clock and reuse the cached version on this launch.
                TrySave(store, attemptKey, attemptTime);
            }
            else if ((!hasLastAttempt || nowUtc.Ticks - ticks >= TimeSpan.TicksPerDay) && TrySave(store, attemptKey, attemptTime))
            {
                // The attempt is already saved, so failures and interrupted requests also count.
                string fetchedVersion = null;
                yield return fetch(version => fetchedVersion = version);
                if (IsVersionTag(fetchedVersion))
                {
                    TrySave(store, versionKey, fetchedVersion);
                    latestVersion = fetchedVersion;
                }
            }

            callback(latestVersion);
        }

        private static bool TrySave(ITransactionalKeyValueStore store, string key, string value)
        {
            try
            {
                store.Set(key, value);
                store.Commit();
                return true;
            }
            catch (PlayerPrefsException exception)
            {
                EngineLogger.LogWarning($"Unable to save the GitHub release cache: {exception.Message}");
                return false;
            }
        }

        private static bool IsVersionTag(string tag)
        {
            return !string.IsNullOrEmpty(tag) && Version.TryParse(tag.TrimStart('v', 'V'), out _);
        }

        private static IEnumerator FetchReleaseVersionAsync(string apiUrl, Action<string> callback)
        {
            using UnityWebRequest request = UnityWebRequest.Get(apiUrl);
            request.SetRequestHeader("User-Agent", GameConstants.AppName);
            request.timeout = 10;
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                EngineLogger.LogError($"Error fetching the latest release: {request.error}");
                yield break;
            }

            string tag;
            try
            {
                JObject releaseInfo = JObject.Parse(request.downloadHandler.text);
                tag = releaseInfo["tag_name"]?.ToString();
            }
            catch (JsonException exception)
            {
                EngineLogger.LogWarning($"Unable to read the latest GitHub release: {exception.Message}");
                yield break;
            }

            callback(tag);
        }
    }
}

