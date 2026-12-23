// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System.Collections.Generic;
    using Battle;
    using Game.Effect.Runtime;
    using Game.Settings;
    using UnityEngine;

    public sealed partial class BattlePreview
    {
        private const int ContactDurationTicks = 21;

        private readonly struct Contact
        {
            internal readonly BattleEvent Hit;
            internal readonly Vector3 Centre;
            internal readonly float Radius;

            internal long Tick => Hit.PhysicalHitSimulationTick;

            internal bool Guard => Hit.Guarded;

            internal bool Critical => Hit.Critical;

            internal Contact(BattleEvent hit, Vector3 centre, float radius = 0)
            {
                Hit = hit;
                Centre = centre;
                Radius = radius;
            }
        }

        private readonly List<Contact> _contacts = new();
        private int _nextCombatEvent;
        private ModernCanvas _combatCanvas;
        private EffectQuality _combatQuality;
        private BattleSession _contactOwner;

        private bool RemasterCombat => _combatQuality != EffectQuality.Original;

        // Replacement monsters can inherit the old formation slot across a scene change.
        private static bool IsCurrentContact(BattleSession combat, BattleEvent hit) =>
            hit.PhysicalHitSimulationTick >= 0 &&
            combat.SimulationTick - hit.PhysicalHitSimulationTick is >= 0 and < ContactDurationTicks &&
            combat.MonsterGeneration(hit.Target) == hit.PhysicalHitTargetGeneration;

        private void CaptureContacts(BattleSession combat, IReadOnlyList<BattleActorSnapshot> actors)
        {
            if (_contactOwner != combat || _nextCombatEvent > combat.Events.Count)
            {
                _contacts.Clear();
                _contactOwner = combat;
                _nextCombatEvent = 0;
            }

            // The shared canvas captures its detail level at creation.
            EffectQuality quality = ModernEffects.Quality;
            if (_combatQuality != quality)
            {
                _combatCanvas?.Dispose();
                _combatCanvas = null;
                _combatQuality = quality;
            }
            if (!RemasterCombat || combat.Status != BattleSessionStatus.Running)
            {
                _contacts.Clear();
                _nextCombatEvent = combat.Events.Count;
                return;
            }
            for (int i = _contacts.Count - 1; i >= 0; i--)
            {
                if (!IsCurrentContact(combat, _contacts[i].Hit))
                    _contacts.RemoveAt(i);
            }

            // Read the resolved recipient, including protection and reflection.
            // No secondary hit test or random draw is involved.
            for (; _nextCombatEvent < combat.Events.Count; _nextCombatEvent++)
            {
                var e = combat.Events[_nextCombatEvent];
                if (!e.IsAttackHit || !IsCurrentContact(combat, e))
                    continue;
                for (int i = 0; i < actors.Count; i++)
                {
                    if (actors[i].Id != e.Target)
                        continue;
                    Vector3 centre = BattleAnimationCatalog.UnityPosition(actors[i].Position) + Vector3.up * 1.4f;
                    _contacts.Add(new Contact(e, centre));
                    break;
                }
            }
        }

        // The fixed step updates attachments before the interpolated pose uploads
        // its mesh. Anchor the burst once, when that pose is ready for display.
        private Contact AnchorContact(Contact contact)
        {
            Vector3 centre = contact.Centre;
            float radius = .86f;
            if (_actors.TryGetValue(contact.Hit.Target, out var actor) && actor.Visible && actor.Model?.Meshes.Length > 0)
            {
                Bounds bounds = BodyBounds(actor) ?? ActorSelectionBounds(actor);
                var body = actor.Object.transform;
                centre = body.TransformPoint(bounds.center);
                Vector3 extents = Vector3.Scale(bounds.extents, body.lossyScale);
                radius = Mathf.Clamp(Mathf.Max(Mathf.Abs(extents.x), Mathf.Abs(extents.z)), .83f, 3.1f);
            }
            return new Contact(contact.Hit, centre, radius);
        }

        private void RenderCombatStrokes(Camera camera)
        {
            bool active = RemasterCombat && _contactOwner is { IsModalPresentation: false, Status: BattleSessionStatus.Running }
                && (_contacts.Count > 0 || _projectiles.Exists(static projectile => projectile.Active));
            // Clear the last visible frame once, then leave the idle mesh alone.
            if (!active && _combatCanvas is not { Count: > 0 })
                return;

            if (_combatCanvas == null)
            {
                if (Effects.StrokeMaterial is not { } material)
                    return;
                _combatCanvas = new ModernCanvas(View.Root, material, 1, true, quality: _combatQuality);
            }
            _combatCanvas.Begin(camera);
            if (active)
            {
                for (int i = 0; i < _contacts.Count; i++)
                {
                    Contact contact = _contacts[i];
                    if (contact.Radius == 0)
                    {
                        contact = AnchorContact(contact);
                        _contacts[i] = contact;
                    }
                    float age = Mathf.Clamp01((_contactOwner.SimulationTick - contact.Tick) / (float)ContactDurationTicks);
                    float depth = Vector3.Dot(contact.Centre - camera.transform.position, camera.transform.forward);
                    float available = depth - camera.nearClipPlane - .35f;
                    if (available > 0)
                        DrawContact(_combatCanvas, contact, View.Root.transform.InverseTransformPoint(contact.Centre), age, available);
                }
                foreach (var projectile in _projectiles)
                {
                    if (!projectile.Active || !_thrownWeapons.TryGetValue((projectile.Actor, projectile.ThrownItemId != 0), out var weapon))
                        continue;

                    // The weapon and canvas share View.Root. Follow the displayed pose
                    // after interpolation instead of leading it by a simulation step.
                    Vector3 point = weapon.Object.transform.localPosition;
                    float angle = projectile.PresentationTick * .31f;
                    Vector3 tangent = _combatCanvas.Right * Mathf.Cos(angle) + _combatCanvas.Up * Mathf.Sin(angle);
                    var tint = new Color(.32f, .93f, 1.44f, .72f);
                    // A pair of counterweights trails the spinning projectile.
                    Vector3 prior = tangent;
                    for (int i = 1; i <= 9; i++)
                    {
                        float phase = angle - .16f * i;
                        Vector3 spoke = _combatCanvas.Right * Mathf.Cos(phase) + _combatCanvas.Up * Mathf.Sin(phase);
                        float strength = 1 - i * .1f;
                        Color wake = new Color(.24f, .86f, 1.63f, .59f * strength);
                        Beam(_combatCanvas, point + spoke * .86f, point + prior * .86f, .069f * strength, wake, .81f);
                        Beam(_combatCanvas, point - spoke * .86f, point - prior * .86f, .069f * strength, wake, .81f);
                        prior = spoke;
                    }
                    Beam(_combatCanvas, point - tangent * .86f, point, .055f, tint);
                    Beam(_combatCanvas, point + tangent * .86f, point, .055f, tint);
                    Beam(_combatCanvas, point - _combatCanvas.Up * .4f, point + _combatCanvas.Up * .4f, .024f, tint);
                }
            }
            _combatCanvas.End();
        }

        private static void DrawContact(ModernCanvas canvas, Contact contact, Vector3 anchor, float age, float available)
        {
            Vector3 centre = anchor - canvas.Forward * Mathf.Min(available, contact.Radius + .24f);
            Color tint = contact.Guard ? new Color(.16f, .72f, 1.64f) : contact.Critical ?
                new Color(1.65f, .25f, .084f) : new Color(1.64f, .81f, .27f);
            float fade = (1 - age) * (1 - age);
            float size = Mathf.Clamp(.85f + contact.Radius * .25f, 1f, 1.48f);
            float reach = size * (contact.Critical ? 2.65f : 1.95f);
            float pulse = Mathf.Clamp01(1f - age * 2.4f);
            Vector3 x = canvas.Right * (size * (.56f + age * 1.2f));
            Vector3 y = canvas.Up * x.magnitude;
            tint.a = pulse;
            if (pulse > 0)
                canvas.Quad(centre - x - y, centre + x - y, centre + x + y, centre - x + y, tint, tint, tint, tint, ModernBrush.Spark);
            if (!contact.Guard && pulse > 0)
            {
                float tilt = (contact.Tick & 16) == 0 ? .63f : -.63f;
                Vector3 slash = (canvas.Right + tilt * canvas.Up).normalized * reach;
                Vector3 tip = centre + slash * (.66f + age);
                Beam(canvas, centre - slash * (.75f - age), tip, .112f * pulse, tint, .58f);
                Beam(canvas, centre - slash * (.44f - age), tip, .04f * pulse, new Color(2f, 1.8f, 1.38f, pulse), .7f);
            }
            if (contact.Critical && !contact.Guard && age is > .056f and < .413f)
            {
                // The delayed second cut opens a notch across the first one.
                float cut = Mathf.Clamp01((age - .056f) * 2.8f);
                float strength = Mathf.Sin(Mathf.PI * cut);
                Vector3 direction = (canvas.Up + ((contact.Tick & 16) == 0 ? -.63f : .63f) * canvas.Right).normalized;
                Vector3 from = centre - direction * (reach * .68f);
                Vector3 to = centre + direction * (reach * (1.7f * cut - .47f));
                Beam(canvas, from, to, .21f * strength, new Color(1.76f, .1f, .019f, strength), .63f);
                Beam(canvas, from, to, .052f * strength, new Color(2, 1.8f, .86f, strength), .49f);
            }
            if (contact.Guard)
            {
                tint.a = fade;
                Vector3 last = default;
                for (int i = 0; i <= 36; i++)
                {
                    float angle = i * Mathf.PI / 18;
                    Vector3 p = centre + size * (.84f + age) * (canvas.Right * (.77f * Mathf.Cos(angle)) + canvas.Up * Mathf.Sin(angle));
                    if (i > 0)
                    {
                        Beam(canvas, last, p, .077f, tint, 1f);
                        if (i % 6 != 0)
                        {
                            float inner = .73f - .16f * age;
                            Beam(canvas, Vector3.Lerp(centre, last, inner), Vector3.Lerp(centre, p, inner),
                                .027f, new Color(.73f, 1.35f, 1.79f, fade), .81f);
                        }
                    }
                    last = p;
                }
            }
            if (!contact.Guard)
            {
                // Smoke follows the chip spray after the white contact flash.
                for (int i = 0; i < 5; i++)
                {
                    Vector3 drift = canvas.Right * Mathf.Sin(i * 2.41f) + canvas.Up * (.31f + .14f * i);
                    Vector3 p = centre + drift * (reach * (.21f + .71f * age));
                    Vector3 a = x * (.37f + .34f * age);
                    Vector3 b = y * (.29f + .21f * age);
                    var ash = new Color(.37f, .19f, .089f, .64f * Mathf.Sin(age * Mathf.PI) * fade);
                    canvas.Quad(p - a - b, p + a - b, p + a + b, p - a + b, ash, ash, ash, ash, ModernBrush.Smoke, age + i);
                }
            }
            for (int i = 0; i < (contact.Critical ? 24 : 15); i++)
            {
                float angle = i * 2.39996f + .13f * (contact.Tick % 23);
                Vector3 direction = canvas.Right * Mathf.Cos(angle) + canvas.Up * Mathf.Sin(angle);
                float r = reach * (.52f + .15f * (i % 5));
                Vector3 tip = centre + direction * (r * (1 - fade + .2f)) - Vector3.up * age * age * .96f;
                tint.a = fade;
                Beam(canvas, tip - direction * (fade * .67f), tip, .063f * size, tint);
            }
            canvas.Light(centre, tint, fade * .68f, 4.3f);
        }

        private static void Beam(ModernCanvas canvas, Vector3 start, Vector3 end, float radius, Color color, float startAlpha = .08f)
        {
            Vector3 side = Vector3.Cross(end - start, canvas.Forward).normalized * radius;
            Color fringe = color;
            fringe.a *= startAlpha;
            canvas.Quad(start - side, end - side, end + side, start + side, fringe, color, color, fringe, ModernBrush.Ribbon);
        }
    }
}
