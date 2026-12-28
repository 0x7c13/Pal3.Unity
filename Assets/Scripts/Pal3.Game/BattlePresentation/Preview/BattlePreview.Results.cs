// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Battle;
    using Core.Contract.Enums;
    using Game.Rendering.Native;
    using UnityEngine;

    public sealed partial class BattlePreview : IBattleResultBodyPort
    {
        private readonly Dictionary<string, BattleResultRoleBody> _resultBodies = new(StringComparer.Ordinal);
        private BattleSession _resultBattle;
        private (BattleResultStep Step, string Text, BattleAbilityDefinition Skill) _prompt;
        private int _resultStep = -1, _musicStops;
        private double _resultStart;
        private readonly Dictionary<string, Texture2D> _resultTextures = new(StringComparer.Ordinal);
        private ResultCardData[] _resultCards;
        private int _resultWarmIndex;

        private static readonly string[] VictoryTextures =
        {
            "bigwin", "back", "face/SLOT", "face/HP-GP-MP", "face/HP", "face/GP", "face/MP"
        };

        internal sealed class ResultCardData
        {
            public BattleActorSnapshot Actor;
            public string Face;
            public string Title;
            public string PreviousTitle;
            public int LevelStep = -1;
            public int Experience;
            public string[] MagicUses;
            public string[] Vitals;
            public string[] PreviousVitals;
            public int ShownExperience;
            public string ExperienceLabel;
            public readonly BattleHudCanvas.VitalLabel Hp = new();
            public readonly BattleHudCanvas.VitalLabel Sp = new();
            public readonly BattleHudCanvas.VitalLabel Mp = new();
        }

        // The counts sit inside the painted result columns, including multi-digit values.
        private static readonly (float X, float Y)[] ResultMagicPositions =
        {
            (51, 108), (120, 108), (51, 134), (120, 134), (51, 160), (120, 160)
        };

        public void BeginResultPresentation(BattleSession combat, BattleAnimationCatalog catalog, BattleResultPresentation result)
        {
            ResetFrames();
            _resultBattle = combat;
            _prompt = default;
            _resultCards = null;
            _resultWarmIndex = 0;
            _resultStart = combat.Tick * BattleSession.StepSeconds;
            _resultStep = -1;
            _musicStops = 0;
            _resultBodies.Clear();
            Camera?.StartList(result.CameraList);
            foreach (BattleResultStep award in result.Sequence.Where(step => step.Kind == BattleResultStepKind.Item))
                Audio.Play("wa006");
            bool victory = combat.Result.Winner == BattleSide.Ally && !combat.Result.Escaped;
            var beforeSettlement = combat.Result.PreSettlementActors.ToDictionary(actor => actor.Id, StringComparer.Ordinal);
            foreach (BattleActorSnapshot actor in result.Actors.Where(actor => actor.Side == BattleSide.Ally))
            {
                ActorView view = BattleActorView(combat, actor);
                // Settlement preserves actor IDs. Use the presentation snapshot
                // as a fallback when the caller omits a pre-settlement actor.
                BattleActorSnapshot before = beforeSettlement.GetValueOrDefault(actor.Id) ?? actor;
                var state = new BattleResultBodyState(actor.Hp, actor.MaxHp, actor.Guarding,
                    actor.States.Any(status => status.State == BattleState.Sleep), actor.States.Any(status => status.State == BattleState.Paralysis));
                bool winAction = victory && (BattleData.Variant == "PAL3A" || before.AliveFlag);
                _resultBodies.Add(actor.Id, new BattleResultRoleBody(BattleData.Variant, combat.CaptureBodyAnimation(actor.Id),
                    catalog.ResultBodyAnimations(view.Actor), state, winAction));
                // HandleWinRoleState turns the whole party, including recovered
                // PAL3 allies who do not play the victory action.
                if (victory)
                    view.Object.transform.rotation = Quaternion.Euler(0, -BattleFacingRules.Initial(actor.Side), 0);
            }
            ApplyResultPresentation(result, false);
        }

        public void PrepareResultBodyPass()
        {
            foreach (BattleResultRoleBody body in _resultBodies.Values)
                body.PrepareStagePass();
        }

        public bool TryStartLevelUp(string actor) => _resultBodies.TryGetValue(actor, out BattleResultRoleBody body) && body.TryStartLevelUp();

        public void ApplyResultPresentation(BattleResultPresentation result, bool advance)
        {
            Time = (float)(_resultStart + result.Tick * BattleSession.StepSeconds);
            SetBladeFrameTime(_resultStart + result.Tick * BattleSession.StepSeconds);
            if (!_runtimeMediaTime.HasValue)
                SampleMedia(Time);
            if (advance)
            {
                Camera?.Advance(BattleSession.StepSeconds, BattleSession.StepSeconds);
#if PAL3
                // The last part of the victory dolly passes inside a tree on Z06.
                // Hold the clear four-second pose while settlement continues.
                if (result.CameraList == 3 && result.Tick == 200 &&
                    string.Equals(_environmentScene, "Z06", StringComparison.OrdinalIgnoreCase))
                    Camera?.StopList();
#endif
                CaptureCamera(result.Tick);
                Trail.Advance(BattleSession.StepSeconds, BattleSession.StepSeconds);
                foreach (var entry in _resultBodies)
                {
                    entry.Value.Step();
                    if (!_actors.TryGetValue(entry.Key, out ActorView actor))
                        continue;
                    BattleBodyAnimationBinding binding = entry.Value.Binding;
                    string clip = binding.CurrentAnimation?.Clip;
                    if (clip == null)
                        continue;
                    if (actor.Action != clip)
                        SetAction(actor, clip);
                    float local = (float)binding.CurrentAnimationTimeSeconds;
                    if (_interpolate)
                        CaptureBody(actor, result.Tick, local, binding.LocalTick, false);
                    if (_interpolate && !result.Completed)
                        actor.Renderer.SampleBattleAttachments(local);
                    else
                        actor.Renderer.SampleAnimation(local);
                    BattleWeaponVisibility visibility = ResultWeaponVisibility(entry.Key, binding);
                    actor.Renderer.SetWeaponVisibility(actor.Visible && visibility.Left, actor.Visible && visibility.Right);
                    actor.Renderer.SampleWeaponBlades(Time, entry.Value.PlaybackRate,
                        entry.Value.BladeSeconds);
                }
            }
            ApplyResultActors(result.Actors);
            Audio.SetMusicGain(result.MusicGain);
            if (result.MusicStopCount != _musicStops)
            {
                Audio.StopMusic();
                _musicStops = result.MusicStopCount;
            }
            if (_resultStep != result.Index && result.HasExecuted)
            {
                _resultStep = result.Index;
                string sound = result.Current?.Kind switch
                {
                    BattleResultStepKind.WinBanner => "wa012",
                    BattleResultStepKind.LoseBanner => "wa013",
                    BattleResultStepKind.LevelUp => "wa014",
                    BattleResultStepKind.SkillLearned or BattleResultStepKind.SkillImproved => "wa015",
                    _ => null
                };
                if (sound != null)
                    Audio.Play(sound);
            }
        }

        private void ApplyResultActors(IReadOnlyList<BattleActorSnapshot> actors)
        {
            _shadows?.Begin();
            for (int i = 0; i < actors.Count; i++)
            {
                BattleActorSnapshot state = actors[i];
                ActorView actor = BattleActorView(_resultBattle, state);
                actor.Visible = actor.Action != null && !state.Escaped && _resultBattle.CoAttackActorVisible(state.Id) &&
                    (state.ModelAliveFlag || state.Side == BattleSide.Ally && state.Hp > 0);
                foreach (UnityEngine.Renderer renderer in actor.Renderers)
                    renderer.enabled = actor.Visible;
                BattleWeaponVisibility weapons = _resultBodies.TryGetValue(state.Id, out BattleResultRoleBody body) ?
                    ResultWeaponVisibility(state.Id, body.Binding) : _resultBattle.WeaponVisibility(state.Id);
                actor.Renderer.SetWeaponVisibility(actor.Visible && weapons.Left, actor.Visible && weapons.Right);
                float blend = state.Movement?.Blend ?? (state.States.Any(status => status.State == BattleState.Invisible) ? .44f : 1f);
                BattleEffectActorSnapshot effect = _resultBattle.CaptureEffectActor(state.Id, _effectActor);
                if (effect?.HasBlend == true)
                    blend = effect.Blend;
                actor.Renderer.SetOpacity(blend);
                if (_shadows != null && GameBoxBattleShadow.IsVisible(BattleData.Variant == "PAL3A", true, state.ModelAliveFlag,
                    state.Side == BattleSide.Ally, state.Hp, blend))
                    _shadows.Add(new GameBoxBattleShadow(actor.Object.transform.position, _shadowRadii[state.Id]));
            }
            _shadows?.End();
        }

        private BattleWeaponVisibility ResultWeaponVisibility(string actorId, BattleBodyAnimationBinding binding)
        {
            if (_resultBattle.Definitions?.Actors.TryGetValue(actorId, out BattleActorDefinition definition) != true)
                return _resultBattle.WeaponVisibility(actorId);
            BattleEquipmentDefinition weapon = definition.EquippedWeapon;
            return BattleWeaponPresentationRules.Visible(BattleData.Variant, definition.Identity,
                binding.RequestedNativeActionIndex, weapon?.WeaponType ?? 0,
                _resultBattle.Pal3AForm(actorId).Kind != BattlePal3AFormKind.Human,
                weapon != null && _resultBattle.WeaponDrawingEnabled(actorId));
        }

        private Texture2D ResultTexture(string name)
        {
            if (!_resultTextures.TryGetValue(name, out Texture2D texture) || texture == null)
            {
                texture = View.GetTexture("basedata.cpk\\ui\\combat\\result\\" + name + ".tga");
                _resultTextures[name] = texture;
            }
            return texture;
        }

        private void ResultSprite(string name, Rect rectangle, float scale = 1f)
        {
            Texture2D texture = ResultTexture(name);
            GUI.DrawTextureWithTexCoords(BattleHudCanvas.ScaleRect(rectangle, scale), texture,
                BattleHudCanvas.SpriteUv(texture, rectangle.size), true);
        }

        public void DrawResultOverlay(BattleResultPresentation result, Rect viewport, Vector4 safeInsets = default)
        {
            if (_resultBattle == null || result == null || result.Completed)
                return;
            Rect reference = new BattleHudViewport(viewport, safeInsets).ReferenceRect;
            if (viewport.width < 16 || viewport.height < 16)
                return;
            using (new BattleHudCanvas(new BattleHudViewport(reference, default)))
            {
                if (result.StatisticsVisible)
                    DrawResultStatistics(result);
                BattleResultStep step = result.HasExecuted ? result.Current : null;
                if (step?.Kind == BattleResultStepKind.WinBanner)
                    GUI.DrawTexture(new Rect(150, -50, 256, 512), ResultTexture("bigwin"));
                else if (step?.Kind == BattleResultStepKind.LoseBanner)
                {
                    // Only the lower-left 152 x 350 pixels of biglose contain the banner.
                    GUI.DrawTextureWithTexCoords(new Rect(324, 125, 152, 350), ResultTexture("biglose"),
                        new Rect(0, 0, 152f / 256, 350f / 512));
                }
                else if (step?.Kind is BattleResultStepKind.LevelUp or BattleResultStepKind.SkillLearned or BattleResultStepKind.SkillImproved or BattleResultStepKind.Money or BattleResultStepKind.Item)
                    DrawResultPrompt(step);
            }
            // A scene transition covers the rendered viewport, including areas
            // outside the fitted original UI canvas and its safe insets.
            if (result.ScreenOpacity > 0)
                BattleGui.Fill(viewport, new Color(0, 0, 0, result.ScreenOpacity));
        }

        private string ResultLabel(string simple, string traditional) => _data.Resources.Codepage == 950 ? traditional : simple;

        private ResultCardData CaptureResultCard(BattleActorSnapshot actor)
        {
            BattleResult result = _resultBattle.Result;
            BattleDefinitions definitions = _resultBattle.Definitions;
            int identity = BattleData.PlayerIdentity(actor.ActorId);
            BattleActorSnapshot before = result.PreSettlementActors.FirstOrDefault(candidate => candidate.Id == actor.Id) ?? actor;
            IReadOnlyList<int> uses = definitions == null ? null : BattleResultStatistics.MagicUseCounts(_resultBattle.Variant, definitions,
                definitions.Actors.GetValueOrDefault(actor.Id)?.Identity ?? identity, before.Skills);
            var counts = new string[ResultMagicPositions.Length];
            for (int i = 0; i < counts.Length; i++)
                counts[i] = (uses?[i] ?? 0).ToString();

            string[] Vitals(BattleActorSnapshot snapshot) =>
                new[] { "精 " + snapshot.Hp, ResultLabel("气 ", "氣 ") + snapshot.Sp, "神 " + snapshot.Mp };

            string name = _data.Database.CombatActorInfos[actor.ActorId].Name;
            return new ResultCardData
            {
                Actor = actor,
                Face = "face/" + identity,
                Vitals = Vitals(actor),
                PreviousVitals = before.Level < actor.Level ? Vitals(before) : null,
                Title = $"{name} {actor.Level} {ResultLabel("级", "級")}",
                PreviousTitle = before.Level < actor.Level ? $"{name} {before.Level} {ResultLabel("级", "級")}" : null,
                Experience = result.Rewards.FirstOrDefault(reward => reward.Actor == actor.Id)?.ExperienceGained ?? 0,
                MagicUses = counts
            };
        }

        private void PrepareResultCards(BattleResultPresentation presentation)
        {
            // The presentation roster is fixed until completion, including PAL3A escape overrides.
            if (_resultCards != null)
                return;
            _resultCards = presentation.Actors.Where(actor => actor.Side == BattleSide.Ally)
                .OrderBy(actor => actor.NativeIndex).Select(CaptureResultCard).ToArray();
            // Use the sequence index so skipping an award cannot leave its old level on screen.
            foreach (var card in _resultCards)
            {
                if (card.PreviousTitle == null)
                    continue;
                for (int i = 0; i < presentation.Sequence.Count; i++)
                {
                    var step = presentation.Sequence[i];
                    if (step.Kind == BattleResultStepKind.LevelUp && step.Actor == card.Actor.Id)
                    {
                        card.LevelStep = i;
                        break;
                    }
                }
            }
        }

        // Use the music fade and victory banner to load one image per game
        // update. Skipping ahead still uses the normal draw-time fallback.
        internal void WarmVictoryCard(BattleResultPresentation result)
        {
            if (_resultWarmIndex < 0 || _resultBattle.Result.Winner != BattleSide.Ally ||
                result.Current?.Kind is not (BattleResultStepKind.MusicFadeOut or BattleResultStepKind.WinBanner))
                return;

            try
            {
                int index = _resultWarmIndex++;
                if (index < VictoryTextures.Length)
                {
                    ResultTexture(VictoryTextures[index]);
                    return;
                }

                PrepareResultCards(result);
                int face = index - VictoryTextures.Length;
                if (face < _resultCards.Length)
                    ResultTexture(_resultCards[face].Face);
                if (face + 1 >= _resultCards.Length)
                    _resultWarmIndex = -1;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A missing optional image must not interrupt settlement.
                _resultWarmIndex = -1;
            }
        }

        private void DrawResultStatistics(BattleResultPresentation presentation)
        {
            PrepareResultCards(presentation);
            for (int index = 0; index < _resultCards.Length; index++)
            {
                ResultCardData data = _resultCards[index];
                BattleActorSnapshot actor = data.Actor;
                Rect card = BattleHudLayout.ResultCard(index, _resultCards.Length, presentation.StatisticsSeconds);
                float scale = card.width / BattleHudLayout.ResultCardSize;
                using (new GUI.GroupScope(card))
                {
                    ResultSprite("back", new Rect(0, 0, 256, 256), scale);
                    Color faceColor = GUI.color;
                    try
                    {
                        GUI.color *= BattleHudLayout.FaceTint(actor, false);
                        ResultSprite(data.Face, new Rect(15, -15, 64, 128), scale);
                    }
                    finally
                    {
                        GUI.color = faceColor;
                    }
                    DrawResultVitals(data, scale);
                    GUIStyle text = BattleHudCanvas.LabelStyle(Math.Max(1, Mathf.RoundToInt(14 * scale)),
                        Color.white, alignment: TextAnchor.MiddleCenter);
                    GUI.Label(BattleHudCanvas.ScaleRect(new Rect(0, 0, 187, 32), scale), data.Title, text);
                    int exp = BattleResultStatistics.Experience(data.Experience, presentation.StatisticsSeconds);
                    GUI.Label(BattleHudCanvas.ScaleRect(new Rect(0, 211, 187, 32), scale), exp.ToString(), text);
                    for (int group = 0; group < ResultMagicPositions.Length; group++)
                    {
                        (float x, float row) = ResultMagicPositions[group];
                        GUI.Label(BattleHudCanvas.ScaleRect(new Rect(x, row, 64, 32), scale), data.MagicUses[group], text);
                    }
                }
            }
        }

        internal void DrawResultVitals(ResultCardData data, float scale)
        {
            BattleActorSnapshot actor = data.Actor;
            Rect hp = new(83, 46, 85, 12);
            Rect gp = new(86, 71, 85, 12);
            Rect mp = new(84, 97, 85, 12);
            DrawResultBar(hp, actor.Hp, actor.MaxHp, "HP", scale);
            DrawResultBar(gp, actor.Sp, actor.MaxSp, "GP", scale);
            DrawResultBar(mp, actor.Mp, actor.MaxMp, "MP", scale);
            // Native labels overlap the tracks: keep their ink above both
            // tracks and fills, while the numerical values remain on top.
            ResultSprite("face/HP-GP-MP", new Rect(66, 42, 64, 67), scale);
            BattleHudCanvas.DrawVitalNumber(hp, actor.Hp, "HP", scale, data.Hp);
            BattleHudCanvas.DrawVitalNumber(gp, actor.Sp, "GP", scale, data.Sp);
            BattleHudCanvas.DrawVitalNumber(mp, actor.Mp, "MP", scale, data.Mp);
        }

        private void DrawResultBar(Rect rect, int value, int maximum, string texture, float scale)
        {
            ResultSprite("face/SLOT", rect, scale);
            float fraction = maximum > 0 ? Math.Clamp(value / (float)maximum, 0, 1) : 0;
            if (fraction > 0)
                ResultSprite(texture == "HP" ? "face/HP" : texture == "GP" ? "face/GP" : "face/MP", BattleHudCanvas.ProgressFill(rect, fraction, true), scale);
        }

        internal string ResultPrompt(BattleResultStep step, out BattleAbilityDefinition skill)
        {
            if (_prompt.Step == step)
            {
                skill = _prompt.Skill;
                return _prompt.Text;
            }
            string actor = _resultBattle.TryGetHudActor(step.Actor, out var source)
                ? _data.Database.CombatActorInfos[source.ActorId].Name : "";
            string ability = _resultBattle.Definitions.Skills.TryGetValue(step.Id, out skill) ? skill.Name : step.Id.ToString();
            string text = step.Kind switch
            {
                BattleResultStepKind.LevelUp => $"{actor}升到 {step.Value} {ResultLabel("级", "級")}",
                BattleResultStepKind.SkillLearned => $"{actor}{ResultLabel("学会", "學會")} {ability}",
                BattleResultStepKind.SkillImproved => $"{actor} {ability} 升到 {step.Value} {ResultLabel("级", "級")}",
                BattleResultStepKind.Money when step.Value == 0 => ResultLabel("金钱已达上限", "金錢已達上限"),
                BattleResultStepKind.Item when step.Value == 0 => $"{_data.Database.GameItemInfos[step.Id].Name}{ResultLabel("已达携带上限", "已達攜帶上限")}",
                BattleResultStepKind.Money => $"得到 {step.Value} {ResultLabel("文钱", "文錢")}",
                BattleResultStepKind.Item => $"得到 {_data.Database.GameItemInfos[step.Id].Name}" + (step.Value == 1 ? "" : " " + step.Value),
                _ => ""
            };
            _prompt = (step, text, skill);
            return text;
        }

        private void DrawResultPrompt(BattleResultStep step)
        {
            string text = ResultPrompt(step, out var skill);
            string panel = "levelup";
            Vector2 size = new(233, 64);
            if (step.Kind is BattleResultStepKind.Money or BattleResultStepKind.Item)
            {
                panel = "getitem";
                size = new Vector2(359, 91);
            }
            else if (skill?.IsMagic == true)
            {
                panel = skill.ElementMask switch
                {
                    1 => "waterlvup",
                    2 => "firelvup",
                    4 => "windlvup",
                    8 => "thunderlvup",
                    16 => "earthlvup",
                    _ => "doublelvup"
                };
                size = new Vector2(302, 75);
            }
            Rect bounds = new((800 - size.x) / 2, (600 - size.y) / 2, size.x, size.y);
            ResultSprite("panel/" + panel, bounds);
            GUI.Label(bounds, text, ResultText);
        }

        private static GUIStyle ResultText => BattleHudCanvas.LabelStyle(14, Color.white, alignment: TextAnchor.MiddleCenter);
    }
}
