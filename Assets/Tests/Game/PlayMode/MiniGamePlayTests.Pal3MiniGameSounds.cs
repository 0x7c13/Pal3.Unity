// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Core.Command.SceCommands;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using NUnit.Framework;
    using Script;
    using State;
    using UnityEngine;

    public sealed partial class MiniGamePlayTests : PlayTestBase
    {
        private sealed class Pal3MiniGameSoundScope : IDisposable
        {
            private readonly MiniGameHost _host = Get<MiniGameHost>();
            private readonly InventoryManager _inventory = Get<InventoryManager>();
            private readonly UserVariableManager _variables = (UserVariableManager)Get<IUserVariableStore<ushort, int>>();
            private readonly ReplayPreferences _preferences = new();
            private readonly Dictionary<int, int> _items;
            private readonly Dictionary<ushort, int> _globals;
            private readonly int _money;
            private readonly Action<string> _sound;
            private readonly MiniGameRandom _random;
            private readonly FieldInfo[] _optionFields;
            private readonly object[] _optionValues;
            private readonly int _skiCallback;
            private readonly GameState _state;
            internal readonly List<string> Sounds = new();

            internal Pal3MiniGameSoundScope()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                Assert.That(_host.Current, Is.Null);
                _items = _inventory.GetAllItems().ToDictionary(item => item.Key, item => item.Value);
                _globals = _variables.ToDictionary(item => item.Key, item => item.Value);
                _money = _inventory.GetTotalMoney();
                MiniGameContext context = _host.Runtime.Context;
                _sound = context.PlaySound;
                _random = _host.Runtime.Random;
                _optionFields = typeof(MiniGameOptions).GetFields(BindingFlags.Instance | BindingFlags.Public);
                _optionValues = _optionFields.Select(field => field.GetValue(context.Options)).ToArray();
                _skiCallback = (int)Field(Get<SkiMiniGame>(), "_lastCallback");
                _state = Get<GameStateManager>().GetCurrentState();
                context.Options.UseFixedSeed = true;
                context.Options.AppraisalSeconds = 600f;
                context.Options.SkiBallDelay = 100f;
                context.PlaySound = Sounds.Add; // Observe dispatch only. Never forward to the audio service.
            }

            public void Dispose()
            {
                try
                {
                    _host.Current?.Dispose();
                }
                finally
                {
                    MiniGameContext context = _host.Runtime.Context;
                    context.PlaySound = _sound;
                    _host.Runtime.Random = _random;
                    for (int index = 0; index < _optionFields.Length; index++)
                        _optionFields[index].SetValue(context.Options, _optionValues[index]);
                    _inventory.RestoreInventory(_money, _items);
                    _variables.RestoreGlobals(_globals);
                    Get<SkiMiniGame>().GetType().GetField("_lastCallback", Members).SetValue(Get<SkiMiniGame>(), _skiCallback);
                    _preferences.Dispose();
                    Get<GameStateManager>().TryGoToState(_state);
                    Assert.That(context.PlaySound, Is.SameAs(_sound));
                }
            }
        }

        private static MiniGameScreen Pal3MiniGameSoundsOpen(bool ski, int seed)
        {
            var host = Get<MiniGameHost>();
            Assert.That(host.Current, Is.Null);
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            host.Runtime.Context.Options.Seed = seed;
            if (ski)
                host.OpenNativeFrame(() => Pal3.Instance.Execute(new MiniGameStartSkiCommand(0)));
            else
            {
                // Controlled repeatable story eligibility; all subsequent results use the actual integration callbacks.
                var variables = Get<IUserVariableStore<ushort, int>>();
                variables.Set(0xFFFC, 0);
                variables.Set(0xFFFD, 0);
                host.OpenNativeFrame(() => Pal3.Instance.Execute(new MiniGameStartAppraisalsCommand()));
            }
            MiniGameScreen screen = host.Current;
            Assert.That(screen, Is.Not.Null);
            ((GameObject)Field(screen, "_owner")).GetComponent<MiniGameDriver>().enabled = false;
            return screen;
        }

        private static IEnumerator Pal3MiniGameSoundsFrame(MiniGameScreen screen, float delta = 0f, MiniGameInput input = default)
        {
            yield return null;
            Assert.That(screen.IsOpen, Is.True);
            screen.Advance(delta, input);
        }

        private static IEnumerator Pal3MiniGameSoundsReady(MiniGameScreen screen)
        {
            yield return Pal3MiniGameSoundsFrame(screen);
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(screen.IsReady, Is.True);
        }
    }
}
#endif
