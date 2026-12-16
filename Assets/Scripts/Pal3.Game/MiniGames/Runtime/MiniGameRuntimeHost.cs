// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.MiniGames
{
    using System;
    using global::Pal3.MiniGames;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;

    internal sealed class MiniGameRuntimeHost : IDisposable
    {
        internal readonly MiniGameData Resources;
        internal readonly TMP_FontAsset Font;
        internal readonly EventSystem Events;
        internal readonly MiniGameContext Context;
        internal readonly bool Manual;
        internal MiniGameRandom Random;
        internal Func<bool> CanOpen;
        internal Func<bool> IsInputBlocked;
        internal Action<MiniGameScreen> Opened;
        internal Func<MiniGameScreen, Action> CaptureOpenFailure;
        internal Action<MiniGameScreen, bool, uint> Closed;
        internal Action<GameObject> Attach = _ => { };

        internal MiniGameScreen Current
        {
            get; private set;
        }

        internal MiniGameRuntimeHost(MiniGameData resources, TMP_FontAsset font, EventSystem events,
            MiniGameContext context, bool manual = false)
        {
            Resources = resources;
            Font = font;
            Events = events;
            Context = context;
            Manual = manual;
        }

        internal MiniGameScreen Open(string title, Action<MiniGameScreen> initialize = null)
        {
            if (Current != null || CanOpen?.Invoke() == false)
                throw new InvalidOperationException("A minigame cannot take over this host.");
            Context.Options.Validate();
            Random = new MiniGameRandom(Context.Options.UseFixedSeed ? Context.Options.Seed : Guid.NewGuid().GetHashCode());
            var screen = Current = new MiniGameScreen(this, title);
            Action recover = null;
            try
            {
                recover = CaptureOpenFailure?.Invoke(screen);
                Opened?.Invoke(screen);
                initialize?.Invoke(screen);
            }
            catch
            {
                try
                {
                    screen.Dispose();
                }
                finally
                {
                    recover?.Invoke();
                }
                throw;
            }
            return screen;
        }

        internal void Finish(MiniGameScreen screen, bool interrupted, uint callback)
        {
            if (!ReferenceEquals(screen, Current))
                return;
            Current = null;
            Closed?.Invoke(screen, interrupted, callback);
        }

        public void Dispose() => Current?.Dispose();
    }
}
