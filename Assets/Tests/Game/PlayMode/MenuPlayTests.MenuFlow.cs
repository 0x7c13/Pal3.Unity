// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using UI;
    using UI.Party;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
        private static readonly string[] MenuInputs = { "mouse", "touch", "keyboard", "gamepad" };

        private static IEnumerator MenuPress(object screen, string input, object action,
            Key key = Key.Enter, GamepadButton button = GamepadButton.South)
        {
            yield return null;
            yield return null;
            if (input == "keyboard")
                yield return NaturalOpeningKey(key);
            else if (input == "gamepad")
            {
                var pad = Gamepad.current;
                if (pad == null || pad.native)
                    pad = CreateTestDevice<Gamepad>();
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
            }
            else
            {
                var root = ((MonoBehaviour)screen).GetComponent<UIDocument>().rootVisualElement;
                var target = root.Query<VisualElement>().ToList().FirstOrDefault(e => e.enabledInHierarchy &&
                    (action is string id ? e.userData?.ToString() == id : Equals(e.userData, action)));
                Assert.That(target, Is.Not.Null, $"{input}: {action}");
                var center = target.worldBound.center;
                yield return ActivatePoint(new Vector2(center.x, Screen.height - center.y), input);
            }
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SpellListShowsNumericRanksAndCoversEachPortraitMask()
        {
            yield return BootAndEnter();
            for (int i = 0; i < 5; i++)
                Get<TeamManager>().AddActor((PlayerActorId)i);
            var progress = Get<PlayerProgressManager>();
            progress.Execute(new ActorAddSkillCommand(0, 302));
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            foreach (var size in new[] { new Vector2Int(1440, 1080), new Vector2Int(1280, 720), new Vector2Int(1600, 720), new Vector2Int(720, 1280) })
            {
                var restore = SetRenderSize(size);
                try
                {
                    yield return null;
                    menu.ShowSpells(0, selected: 302);
                    yield return null;
                    yield return null;
                    var screen = Field(menu, "_party");
                    var profile = (VisualElement)Field(screen, "_profile");
                    var circles = profile.Query<VisualElement>(className: "member").ToList();
                    Assert.That(circles.Count, Is.EqualTo(5));
                    foreach (var circle in circles)
                    {
                        var portrait = circle.Q<Image>();
                        var bounds = portrait.parent.worldBound;
                        Assert.That(bounds.height, Is.Positive);
                        Assert.That(portrait.worldBound.yMax, Is.AtLeast(bounds.yMax - 1f), size.ToString());
                        Assert.That(portrait.worldBound.yMin, Is.LessThan(bounds.yMin));
                    }
                    var list = (VisualElement)Field(screen, "_list");
                    var row = list.Children().Single(element => element.userData is Spell { Id: 302 });
                    string rank = $"Lv. {((Spell)row.userData).Rank}";
                    var label = row.Query<Label>().ToList().Single(element => element.text == rank);
                    Assert.That(label.worldBound.width, Is.Positive);
                    Assert.That(label.worldBound.xMax, Is.LessThanOrEqualTo(row.worldBound.xMax));
                }
                finally
                {
                    restore();
                }
                yield return null;
                yield return null;
            }
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RecoveryKeepsTheChosenRecipientAcrossConfirmations()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
            Pal3.Instance.Execute(new TeamAddOrRemoveActorCommand(1, 1));
            progress.Execute(new PlayerSetProgressCommand(0, 42, progress.GetEquipment(0, EquipmentSlot.Weapon)));
            progress.Execute(new ActorAddSkillCommand(0, 302));
            inventory.TryAdd(6201, 16);
            menu.ShowMenu();
            foreach (string input in MenuInputs)
            {
                progress.Execute(new TeamSetAttributeToFullCommand());
                progress.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Hp, 1));
                progress.TrySetSkillUses(0, 302, 0);
                menu.ShowSpells(0, selected: 302);
                var screen = Field(menu, "_party");
                if (input is "mouse" or "touch")
                {
                    var spell = ((List<Spell>)Field(screen, "_rows")).Single(s => s.Id == 302);
                    yield return MenuPress(screen, input, spell);
                    Assert.That(Field(screen, "_target"), Is.EqualTo(-1), input);
                }
                yield return MenuPress(screen, input, "Cast");
                Assert.That(Field(screen, "_target"), Is.EqualTo(0), input);
                yield return MenuPress(screen, input, "Cast");
                Assert.That(Field(screen, "_target"), Is.EqualTo(0), input);
                yield return MenuPress(screen, input, "Cast");
                Assert.That(progress.GetSkills(0).Single(s => s.Id == 302).Uses, Is.EqualTo(2), input);

                progress.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Hp, 1));
                int before = inventory.GetQuantity(6201);
                menu.ShowInventory(selected: 6201);
                screen = Field(menu, "_party");
                yield return MenuPress(screen, input, "Use");
                yield return MenuPress(screen, input, "Use");
                yield return MenuPress(screen, input, "Use");
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(before - 2), input);

                progress.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Hp, progress.GetMaximumAttributes(0)[0] - 1));
                progress.Execute(new ActorSetAttributeValueCommand(1, (int)ActorAttributeType.Hp, 1));
                menu.ShowInventory(selected: 6201);
                screen = Field(menu, "_party");
                yield return MenuPress(screen, input, "Use");
                yield return MenuPress(screen, input, "Use");
                Assert.That(Field(screen, "_target"), Is.EqualTo(0), input);
                if (input is "keyboard" or "gamepad")
                    yield return MenuPress(screen, input, "Use");
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(before - 3), input);
                Assert.That(progress.GetCurrentAttributes(1)[0], Is.EqualTo(1), input);
            }
            menu.HideMenu();
        }
    }
}
