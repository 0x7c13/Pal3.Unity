// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Linq;
    using System.Reflection;
    using Settings;
    using UnityEngine;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class UnlockPreferences : IDisposable
        {
            private readonly string[] _keys;
            private readonly bool[] _existed;
            private readonly int[] _values;

            internal UnlockPreferences()
            {
                string prefix = (string)Field(Get<GameSettings>().Progress, "_prefix");
                var movies = UI.Library.GalleryController.MovieKeys.Select(key => prefix + key);
#if PAL3
                var mini = Enumerable.Range(1, 3).Select(id => prefix.Replace(".Movie.", ".MiniGame.") + id);
#elif PAL3A
                var mini = Array.Empty<string>();
#endif
                _keys = movies.Concat(mini).Distinct().ToArray();
                _existed = _keys.Select(PlayerPrefs.HasKey).ToArray();
                _values = _keys.Select(key => PlayerPrefs.GetInt(key)).ToArray();
                foreach (string key in _keys)
                    PlayerPrefs.DeleteKey(key);
            }

            public void Dispose()
            {
                for (int i = 0; i < _keys.Length; i++)
                    if (_existed[i])
                        PlayerPrefs.SetInt(_keys[i], _values[i]);
                    else
                        PlayerPrefs.DeleteKey(_keys[i]);
                PlayerPrefs.Save();
            }
        }

    }
}
