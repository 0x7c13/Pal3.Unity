// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect.Runtime
{
    using Mathf = UnityEngine.Mathf;
    using static ModernMotif;

    // IDs are flexeff groups, not skill IDs. Some are also used outside of
    // battle, where the script supplies a different origin and timing.
    internal static class ModernEffectCatalog
    {
        internal static ModernMotif Resolve(int group, bool pal3A, bool battle, int? abilityId = null)
        {
            if (group == -1)
                return Portal;
            if (!battle)
            {
                return (pal3A, group) switch
                {
                    (true, 164) or (false, 255 or 468) => Transform,
                    (true, 315) => Revert,
                    (true, 160) or (false, 465) => Bridge,
                    (false, 276 or 277 or 278) or (true, 258 or 388 or 389) => Dream,
                    (false, 259 or 260 or 261) or (true, 259 or 261 or 172 or 173 or 91 or 570) => Mandala,
                    (false, 251 or 252 or 266 or 270 or 314 or 341 or 515) or (true, 320 or 322 or 323) => Wraith,
                    (false, 6 or 12 or 14 or 15 or 224 or 240 or 254 or 256 or 257 or 262 or 263 or 331 or 332 or 450 or 452 or 453 or 454 or 455 or 456 or 458 or 467) => Flare,
                    (true, 29 or 170 or 171 or 174 or 177 or 181 or 182 or 186 or 187 or 202 or 217 or 254 or 257 or 281 or 285 or 287 or 289 or 316 or 359 or 404) => Flare,
                    (false, 337) or (true, 34 or 40 or 330 or 331) => Wind,
                    (false, 25 or 368 or 369) or (true, 50 or 282) => Thunder,
                    (false, 290 or 295 or 297 or 457) or (true, 211 or 290 or 355) => Heal,
                    (false, 376) => Earth,
                    (false, 339) => Poison,
                    (true, 27 or 45 or 231 or 325 or 358 or 397 or 408 or 409) => Fire,
                    (false, 83 or 98 or 175 or 264 or 265 or 275 or 389 or 400 or 451) => Finish,
                    (true, 175 or 176 or 205 or 206 or 209 or 292 or 297 or 424) => Finish,
                    (true, 9 or 157 or 178 or 179 or 194 or 198 or 201 or 230 or 283 or 299 or 314 or 318 or 328 or 333 or 335 or 344 or 345 or 351 or 356 or 360 or 361 or 365 or 189 or 362 or 373 or 377 or 381 or 385 or 367 or 400 or 401 or 407 or 411) => Finish,
                    _ => Accents
                };
            }
            // PAL3 also binds these encounter groups to an elixir and two attacks.
            if (group is 321 or 324 or 325 && (pal3A || !abilityId.HasValue))
                return MonsterEvent;
            return pal3A ? Expansion(group) : Original(group);
        }

        private static ModernMotif Original(int group) => group switch
        {
            336 or 337 or 365 or 414 or 415 => Wind,
            368 or 369 or 370 or 371 or 372 or 416 => Thunder,
            374 or 421 => Water,
            373 or 375 or 417 => Ice,
            367 or 473 or 475 or 476 or 493 or 418 or 422 => Fire,
            376 or 377 or 478 or 479 or 419 or 513 => Earth,
            338 or 339 or 363 or 378 or 379 or 380 or 398 => Poison,
            >= 280 and <= 290 or >= 295 and <= 306 or 347 or 349 or 350 or 352 or 353 or 356 or 432 => Heal,
            >= 291 and <= 294 or 351 => Revive,
            308 or 309 or 312 or 386 or 391 or >= 316 and <= 323 or 355 or 357 or 358 or 359 => Shield,
            185 or 420 or >= 423 and <= 431 or >= 433 and <= 436 or 382 or 388 or 395 or 396 or 407 or 409 or 411 or 412 or 438 or 448 or 506 or 512 => Sword,
            437 => Ultimate,
            392 or 393 or 354 => Coins,
            366 or 413 => Blizzard,
            470 => Impact,
            472 or 480 => Meteor,
            7 or >= 439 and <= 447 or 449 => Finish,
            310 or >= 324 and <= 335 or >= 343 and <= 346 or 360 or 361 or 362 or 364 or 384 or 397 or >= 399 and <= 406 or 484 or 488 or 494 or 511 => Finish,
            307 or 387 or 389 or 390 or 315 or 311 or 313 or 314 or 342 or 348 or 394 or 485 or 503 => Spirit,
            _ => Accents
        };

        private static ModernMotif Expansion(int group) => group switch
        {
            40 or 43 or 44 or 105 or 915 or 919 => Wind,
            50 or 51 or 53 or 54 or 71 or 104 or 534 or 926 or 927 => Thunder,
            58 or 102 or 529 or 567 => Water,
            55 or 84 => Ice,
            45 or 47 or 49 or 72 or 103 or 107 or 941 or 948 => Fire,
            60 or 61 or 62 or 65 or 106 or 900 => Earth,
            74 or 75 or 76 or 77 or 81 or 85 or 88 or 115 or 149 => Poison,
            19 or 41 or 46 or 56 or 59 or 64 or 66 or 67 or 83 or >= 130 and <= 137 or 249 or 531 => Heal,
            57 or 68 or 138 => Revive,
            91 or 110 or 95 or 96 or 556 or 548 or 543 or 595 or 42 or 52 or 63 or 70 or 78 or 80 or 82 or 87 or 193 => Shield,
            185 or 571 or 572 or 577 or 579 or 560 or 554 or 92 or 93 or 524 or 538 or 557 or 558 or 599 or 924 or 925 => Sword,
            587 or 590 => Ultimate,
            192 or 196 or 197 or 203 => Coins,
            69 => Blizzard,
            470 => Impact,
            48 or 73 => Meteor,
            164 => Transform,
            559 or 605 => Finish,
            7 or 89 or 90 or 281 or 288 or 290 or 295 or 317 or 318 or 319 or 336 or 337 or 343 or 349 or 352 or 353 or 357 => Finish,
            >= 367 and <= 374 or 376 or 377 or 400 or 404 or >= 420 and <= 428 or 479 or 480 or 594 => Finish,
            880 or 962 or 969 or 978 or 985 or 993 or 998 or 1009 or 1014 or 1020 => Finish,
            79 or 86 or 94 or 101 or 108 or >= 111 and <= 114 or >= 116 and <= 129 or >= 139 and <= 148 or >= 216 and <= 227 or >= 240 and <= 245 => Finish,
            253 or 523 or 527 or 533 or 546 or 566 or 570 or 606 or 612 or 613 or >= 901 and <= 905 or 907 or 909 or 920 or 923 or 932 or 936 or 937 or 939 => Finish,
            100 or 109 or 256 or 304 or 305 or 578 or 535 or 575 or 97 or 98 or 99 or 539 or 540 or 545 or 547 or 607 => Spirit,
            _ => Accents
        };

        // Co-attacks start outside the ordinary ability path. Use the original
        // work slot for their shared impact. Group 7 is a delayed line of blasts.
        internal static float? CinematicPeak(int group, bool pal3A) => (pal3A, group) switch
        {
            // The original sword movies flare later than the generic charge
            // estimate. Match their visible burst without moving battle ticks.
            (false, 430) => 4.44f,
            (false, 436) => 6.16f,
            (false, 7) => 9.6f,
            (true, 7) => .2f,
            (false, 439 or 443 or 449) or (true, 962 or 998) => 11f,
            (false, 440 or 442) or (true, 1020) => 12f,
            (false, 441) => 7f,
            (false, 444) or (true, 1009) => 9f,
            (false, 445) => 14f,
            (false, 446) => 8f,
            (false, 447) or (true, 985 or 880) => 10f,
            (true, 969) => 6.5f,
            (true, 978) => 10.5f,
            (true, 993) => 10.7f,
            (true, 1014) => 7.5f,
            _ => null
        };

        // Keep both native groups. The hammer aftershock reuses a healing spell,
        // the first banner group draws both banners, and only the receiver
        // should get the water arrows. Group 567 is the caster's animation.
        internal static bool UseOriginalGroupOnly(int group, bool pal3A, int? abilityId) =>
            pal3A && (abilityId, group) is (7702, 242) or (4503, 305) or (4204, 567);

        // Both groups converge on the same receivers at the work marker.
        // The first group owns the shared impact, including its pre-flash.
        internal static bool DrawSharedImpact(int group, bool pal3A, int? abilityId) =>
            !pal3A || (abilityId, group) is not ((4103, 557) or (4403, 577) or (7709, 925) or (7710, 927) or (7713, 948));

        // Electric Snare (1.5 s) and Slowing Sand (2 s) share their group.
        // Allow for round-off when the renderer recovers hit from time - offset.
        internal static bool IsElectricSnare(int group, bool pal3A, float hit) =>
            group == (pal3A ? 79 : 362) && UnityEngine.Mathf.Abs(hit - 1.5f) < .001f;

        // Transformation lights use an absolute timeline even when the source group is short.
        internal const float TransformationEnd = 1.78f;

        // Visual tails are measured from impact. They never extend a battle task.
        internal static float Afterglow(int group, bool pal3A, float hit) => (pal3A, group) switch
        {
            (true, 605) => Mathf.Max(1.1f, TransformationEnd - hit),
            (false, 430) => 2.35f,
            (false, 437) => 3.3f,
            (false, 475) or (true, 72) => 1.83f,
            _ when IsElectricSnare(group, pal3A, hit) => 2.14f,
            _ => 1.1f
        };

        internal static bool IsMissile(int group, bool pal3A) => pal3A
            ? group is >= 112 and <= 114 or >= 116 and <= 128
            : group is >= 343 and <= 346 or 397 or >= 399 and <= 406;

        // Retain identifying model silhouettes and floor glyphs on layered cues.
        internal static bool Replace(int group, bool pal3A, bool battle, ModernMotif motif)
        {
            if (!battle)
                return motif is Transform or Revert;
            if (pal3A ? group is 79 or 605 : group == 362)
                return true;
            // The hammer reuses remedy 242. Preserve its authored visuals.
            if (pal3A && group is >= 139 and <= 148 or 240 or 241 or >= 243 and <= 245)
                return true;
            if (pal3A ? group is 529 or 567 : group is >= 296 and <= 306 or >= 415 and <= 438)
                return false;
            return motif is Wind or Thunder or Water or Ice or Fire or Poison or Heal or Revive or Blizzard or Impact or Earth or Meteor ||
                (pal3A ? group is 192 or 196 : group == 392);
        }

        // These authored bursts combine many additive cards. Keep their
        // identifying artwork below the new focal point, even at the peak.
        internal static float OriginalWeight(int group, bool pal3A, bool battle) => (battle, pal3A, group) switch
        {
            // Preserve the original star and its ascending copies in the revival rite.
            (true, false, 435) => .87f,
            (true, false, >= 296 and <= 300) => .2f,
            (true, false, >= 301 and <= 306 or 321 or 322) => .04f,
            (true, false, 411 or 425 or 506) or (true, true, 109 or 256) => .12f,
            // Reduce dense additive sheets under the choreographed finish.
            // The actors, weapon meshes and original camera animation stay intact.
            (true, false, 437) => .155f,
            (true, false, 430) => .088f,
            (true, false, 345) or (true, true, 114) => .081f,
            (true, false, 442) or (true, true, 993) => .093f,
            (true, false, 443) or (true, true, 1014) => .28f,
            (true, true, 880 or 978) => .39f,
            (true, _, 185) => .28f,
            (true, false, 316 or 317) or (true, true, 42) => .15f,
            (true, false, 318 or 319) or (true, true, 52 or 63) => .65f,
            (true, false, 358 or 359) or (true, true, 78 or 80) => .12f,
            (true, false, 323) or (true, true, 82) => .26f,
            (true, false, 357) or (true, true, 70) => .75f,
            (true, false, 415 or 416 or 417 or 419) => .82f,
            (true, false, 418 or 421 or 422) => .48f,
            (true, false, 426 or 427 or 428) => .043f,
            (true, true, 122) => .052f,
            (true, true, 587) => .24f,
            (true, true, 548 or 556) => .19f,
            (true, true, 590) => .19f,
            (false, false, 452 or 337 or 376) or (false, true, 40) => .13f,
            (false, false, 368 or 369 or 256) or (false, true, 50 or 170 or 174) => .23f,
            (false, _, 254) or (false, true, 230) => .15f,
            (false, false, 14) => .22f,
            (false, false, 389) => .24f,
            (false, false, 450) => .18f,
            (false, true, 201 or 344) => .08f,
            (false, true, 282) => .09f,
            (false, false, 251 or 252 or 266 or 270 or 341 or 175 or 275 or 453 or 454 or 455 or 457 or 458) => .35f,
            (false, true, 9 or 91 or 157 or 171 or 177 or 178 or 179 or 189 or 281 or 289
                or 290 or 299 or 316 or 320 or 322 or 323 or 325 or 333 or 355 or 359 or 367 or 397 or 401 or 404 or 408) => .35f,
            (true, false, 406) or (true, true, 120) => .21f,
            (true, false, 354 or 397 or 402 or 423) or (true, true, 93 or 119 or 129 or 203) => .32f,
            (true, false, 390 or 391 or 393 or 396 or 429 or 436 or 438 or 448) or (true, true, 538 or 599) => .18f,
            _ => 1f
        };

        internal static bool IsElementWheel(int group, bool pal3A) => pal3A && group is >= 102 and <= 106;

        internal static bool FollowsTargets(ModernMotif motif, int group, bool pal3A, bool battle)
        {
            if (battle)
            {
                // AI field spells list the caster as a target, but the wheel stays at the arena origin.
                if (IsElementWheel(group, pal3A))
                    return false;

                // The first stage of Tiger and Oblivion stays on the caster.
                if (pal3A && group is 571 or 590)
                    return false;

                // Only the impact brush moves. Native projectiles retain their flight.
                if (IsMissile(group, pal3A))
                    return true;
                if (pal3A ? group is 99 or 108 : group is 315 or 390 or 417 or 421 or 432 or 485 or 503)
                    return true;
            }
            return motif is Wind or Blizzard or Earth or Meteor or Fire or Thunder or Ultimate or Sword;
        }

        internal static float Height(ModernMotif motif, bool area, int group, bool pal3A, bool battle)
        {
            // The close shots need space for the calligraphy. The final two
            // sword moves (437, 438) still use their full-stage composition.
            if (battle && !pal3A && group is >= 415 and <= 436)
                return 4.35f;
            return DefaultHeight(motif, area);
        }

        private static float DefaultHeight(ModernMotif motif, bool area) => motif switch
        {
            Accents => 1f,
            Bridge => 3.6f,
            Portal => 3.25f,
            Impact => 2.6f,
            _ => area ? 7.6f : 3.7f
        };

        internal static float Peak(ModernMotif motif, float duration) => duration <= 0 ? .25f : motif switch
        {
            Transform or Revert => Mathf.Min(.25f, duration * .25f),
            Impact => Mathf.Min(.04f, duration),
            Ultimate => Mathf.Min(2f, duration),
            _ => Mathf.Min(1.5f, duration * .5f)
        };
    }
}
