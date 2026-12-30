// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using GameSystems.Team;
    using NUnit.Framework;
    using UI;
    using UI.Party;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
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
    }
}
