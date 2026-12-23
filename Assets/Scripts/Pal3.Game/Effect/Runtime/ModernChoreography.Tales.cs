// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect.Runtime
{
    using UnityEngine;

    internal static partial class ModernChoreography
    {
        private readonly partial struct Frame
        {
            // Each cue runs on the existing scene clock. The script still owns
            // visibility, the original props, and the timing of every callback.
            private void Tale()
            {
                // A few callbacks end before the animated child reaches its
                // crest. Keep the added light on that child through its exit.
                if (!_pal3A && _group == 341)
                {
                    new Frame(_canvas, _time, 1.82f, 2.56f, _seed, _group, false).MainStory();
                }
                else if (_pal3A && _group is 299 or 408)
                {
                    float end = _group == 299 ? 3.34f : 1.63f;
                    new Frame(_canvas, _time, end * .73f, end, _seed, _group, true).SideStory();
                }
                else if (_pal3A)
                {
                    SideStory();
                }
                else
                {
                    MainStory();
                }
            }

            private void MainStory()
            {
                switch (_group)
                {
                    case 6:
                        SoulWake(Frost, 3, 1.7f, .27f, .72f);
                        break;
                    case 12:
                        Plumes(Gold, 13, .61f, 1.64f);
                        break;
                    case 14:
                        Shatter(Gold, .26f, .02f, .84f);
                        DriftBank(AmberDust, .86f, .52f, -.63f);
                        break;
                    case 15:
                        GroundInk(Pearl, .77f, -.81f);
                        Shatter(Frost, .09f, .34f, .98f);
                        break;
                    case 25:
                        ArcLock(5, .56f, .47f);
                        break;
                    case 83:
                        DriftBank(new Color(.17f, .36f, .62f), .68f, .71f, -.56f);
                        break;
                    case 98:
                        GroundInk(Frost, .87f, .49f);
                        SoulLens(Frost, .68f, .93f, true);
                        Shatter(Gold, .62f, .48f, .66f);
                        break;
                    case 175:
                        Vault(Indigo, 7, .59f, 1.42f);
                        GroundInk(Frost, .96f, -.36f);
                        break;
                    case 224:
                        Talons(Pearl, .23f);
                        break;
                    case 240:
                        Plumes(Frost, 19, 1.13f, 1.95f);
                        break;
                    case 251:
                        GroundInk(Orchid, .95f, -1.9f, true);
                        SoulWake(Orchid, 7, -1.38f, .62f, -1.24f);
                        DriftBank(Indigo, .51f, .27f, 3.4f);
                        break;
                    case 252:
                        DriftBank(Indigo, .35f, 1.28f, 2.1f);
                        SoulWake(Orchid, 4, 1.62f, .29f, .57f);
                        break;
                    case 255:
                        SoulWake(Frost, 4, 1.17f, .42f, 1.21f);
                        Shatter(Pearl, .71f, .41f, .44f);
                        break;
                    case 259:
                        FiveSeats(1.06f, .58f);
                        break;
                    case 263:
                        FlameWreath(15, .43f, .86f);
                        Shatter(Ember, .48f, .53f, 1.12f);
                        break;
                    case 264:
                        SoulWake(Jade, 5, 1.13f, .47f, .89f);
                        Plumes(Jade, 12, .64f, -.89f);
                        break;
                    case 265:
                        SoulLens(Gold, .77f, .57f, true);
                        break;
                    case 266:
                        SuspendedOrb(1.38f, .23f);
                        Fetters(Ember, .52f, 1.38f);
                        SoulLens(Vermilion, 1.38f, .62f, true);
                        break;
                    case 270:
                        SoulWake(Jade, 5, 1.66f, .37f, -.21f);
                        SoulLens(Frost, .46f + .63f * _windup, .41f, false);
                        break;
                    case 275:
                        GroundInk(Gold, .86f, .14f);
                        break;
                    case 276:
                        SoulLens(Jade, .63f, .65f, true);
                        break;
                    case 277:
                        Plumes(Jade, 11, .67f, -1.16f);
                        break;
                    case 278:
                        SoulWake(Jade, 2, -.91f, .41f, .56f);
                        Shatter(Pearl, .58f, .32f, .43f);
                        break;
                    case 290:
                        Plumes(Pearl, 25, .86f, 1.62f);
                        GroundInk(Frost, .65f, 1.7f);
                        break;
                    case 295:
                        PetalCup(Orchid, .65f);
                        break;
                    case 297:
                        Spring(.83f);
                        GroundInk(Frost, .86f, -.41f);
                        break;
                    case 314:
                        DriftBank(Indigo, .52f, 1.16f, -1.37f);
                        SoulLens(Orchid, .82f, .44f, false);
                        break;
                    case 331:
                        Shatter(Gold, .69f, 0, .57f);
                        break;
                    case 332:
                        SoulLens(Jade, .58f, .53f, true);
                        Shatter(Jade, .57f, .14f, .36f);
                        break;
                    case 339:
                        DriftBank(new Color(.48f, .71f, .06f), .89f, .43f, 2.37f);
                        break;
                    case 341:
                        Fetters(Vermilion, .86f, 1.04f);
                        SoulWake(Indigo, 4, -1.16f, .69f, -.37f);
                        Shatter(Ember, .47f, 1.77f, .93f);
                        GroundInk(Ember, .74f, 0, true);
                        break;
                    case 389:
                        Plumes(Jade, 16, .54f, -.94f);
                        SoulWake(Gold, 2, .82f, .36f, .93f);
                        break;
                    case 400:
                        Shatter(Pearl, .17f, .01f, .64f);
                        break;
                    case 450:
                        Shatter(Gold, .47f, .09f, .86f);
                        Plumes(Gold, 8, .49f, .86f);
                        break;
                    case 451:
                        GroundInk(Jade, .48f, .77f);
                        SoulWake(Gold, 2, .86f, .22f, .16f);
                        break;
                    case 453:
                        GroundInk(Frost, .92f, .72f);
                        SoulWake(Frost, 3, -1.13f, .69f, .74f);
                        SoulLens(Pearl, .4f, .78f, true);
                        break;
                    case 454:
                        Wings(true);
                        Plumes(Frost, 13, .8f, 1.1f);
                        break;
                    case 455:
                        ArcLock(4, .69f, 1.45f);
                        FlameWreath(13, .58f, .43f);
                        GroundInk(Frost, .84f, -.37f);
                        break;
                    case 456:
                        Shatter(Jade, .37f, .08f, .76f);
                        Plumes(Jade, 18, .76f, .92f);
                        break;
                    case 457:
                        GroundInk(Orchid, .91f, -.43f);
                        Plumes(Orchid, 24, .82f, 1.55f);
                        break;
                    case 458:
                        Shatter(Frost, .33f, .22f, 1.15f);
                        Plumes(Pearl, 27, 1.14f, -1.67f);
                        break;
                    case 515:
                        SoulWake(Indigo, 3, -.96f, .37f, -1.41f);
                        DriftBank(new Color(.15f, .025f, .23f), .66f, .55f, .76f);
                        break;
                }
            }

            private void SideStory()
            {
                switch (_group)
                {
                    case 9:
                        FiveSeats(.74f, .54f);
                        Vault(Indigo, 5, .63f, 1.16f);
                        break;
                    case 27:
                        FlameWreath(16, .63f, .63f);
                        break;
                    case 29:
                        SoulWake(Pearl, 4, -1.75f, .34f, -.14f);
                        break;
                    case 34:
                        Plumes(Jade, 23, .95f, -.78f);
                        break;
                    case 45:
                        FlameWreath(10, .28f, .8f);
                        Shatter(Ember, .49f, .21f, .71f);
                        break;
                    case 91:
                        FiveSeats(.63f, -.65f);
                        SoulLens(Indigo, .52f, .63f, true);
                        break;
                    case 157:
                        Vault(Orchid, 8, .56f, -.98f);
                        GroundInk(Orchid, .84f, .52f);
                        Shatter(Pearl, .29f, .46f, .71f);
                        break;
                    case 160:
                        SoulWake(Frost, 2, .31f, .71f, -.71f);
                        break;
                    case 164:
                        Talons(Ember, .34f);
                        GroundInk(Gold, .79f, .14f, true);
                        break;
                    case 171:
                        SoulLens(Orchid, .61f, .78f, false);
                        Shatter(Pearl, .6f, .18f, .78f);
                        break;
                    case 172:
                        SoulWake(Gold, 2, .92f, .42f, .71f);
                        SoulLens(Gold, .96f, .63f, true);
                        break;
                    case 173:
                        SoulWake(Frost, 3, -1.42f, .53f, -.45f);
                        Vault(Jade, 5, .61f, 1.34f);
                        break;
                    case 175:
                        CupOrbit(-1);
                        break;
                    case 176:
                        CupOrbit(1);
                        break;
                    case 177:
                        Plumes(Pearl, 17, .58f, -1.37f);
                        SoulWake(Orchid, 3, 1.42f, .42f, -1.22f);
                        break;
                    case 178:
                        Vault(Orchid, 9, .81f, -1.48f);
                        Shatter(Indigo, .72f, .31f, .96f);
                        break;
                    case 179:
                        GroundInk(Indigo, 1.06f, .41f);
                        DriftBank(Orchid, 1.06f, .28f, -.94f);
                        break;
                    case 181:
                        SoulLens(Pearl, .26f, .39f, true);
                        break;
                    case 182:
                        SoulWake(Gold, 5, .92f, .67f, .08f);
                        Shatter(Pearl, .51f, .23f, .69f);
                        break;
                    case 186:
                        Shatter(AmberDust, .12f, .02f, .96f);
                        DriftBank(AmberDust, .76f, .28f, -.2f);
                        break;
                    case 187:
                        Shatter(Pearl, .78f, .05f, .91f);
                        break;
                    case 189:
                        ArcLock(5, .74f, 1.14f);
                        Card(Up * 1.14f, _canvas.Right * .72f, _canvas.Up * .72f,
                            Ink(Frost, Presence * .81f), ModernBrush.Seal, _time * -.54f);
                        Shatter(Frost, .37f, .31f, 1.06f);
                        Shatter(Pearl, 1.08f, 2.73f, .78f);
                        break;
                    case 194:
                        DriftBank(AmberDust, 1.07f, .72f, .73f);
                        break;
                    case 198:
                        SoulWake(Pearl, 3, .69f, .32f, -.87f);
                        break;
                    case 201:
                        SoulWake(Ember, 6, -1.2f, .63f - .47f * _windup, .26f);
                        SoulLens(Gold, .22f, .71f, true);
                        break;
                    case 202:
                        SoulLens(Frost, .36f, .41f, false);
                        Shatter(Frost, .28f, .07f, .55f);
                        break;
                    case 205:
                        MirrorSweep();
                        break;
                    case 206:
                        SoulLens(Orchid, .83f, .6f, true);
                        SoulWake(Indigo, 2, .94f, .19f, .72f);
                        break;
                    case 209:
                        FiveSeats(.58f, 1.47f);
                        SoulLens(Gold, .42f, .47f, true);
                        break;
                    case 211:
                        Shatter(Gold, .17f, .08f, .83f);
                        Plumes(Gold, 26, .86f, -.89f);
                        break;
                    case 217:
                        Shatter(Pearl, .04f, 0, 1.05f);
                        Shatter(Gold, .19f, .24f, .72f);
                        break;
                    case 230:
                        Shatter(Ember, .48f, .16f, 1.16f);
                        DriftBank(AmberDust, .77f, 1.25f, .68f);
                        break;
                    case 231:
                        GroundInk(Ember, .85f, .24f, true);
                        FlameWreath(11, .47f, .41f);
                        break;
                    case 257:
                        SoulWake(Indigo, 2, .67f, .25f, 1.36f);
                        SoulLens(Pearl, .59f, .39f, true);
                        break;
                    case 258:
                        SoulLens(Jade, .8f, .63f, false);
                        Plumes(Jade, 8, .49f, .81f);
                        break;
                    case 259:
                        SoulWake(Frost, 4, -.84f, .93f, 1.16f);
                        break;
                    case 281:
                        Wings(false);
                        SoulWake(Pearl, 2, 1.14f, .36f, -.74f);
                        break;
                    case 282:
                        ArcLock(3, .73f, 2.42f);
                        GroundInk(Indigo, .93f, 0, true);
                        break;
                    case 283:
                        SoulWake(Indigo, 3, -.73f, .38f, -.24f);
                        break;
                    case 285:
                        Vault(Pearl, 5, .43f, .89f);
                        break;
                    case 287:
                        SoulLens(Gold, .58f, .46f, true);
                        DriftBank(AmberDust, .49f, .23f, 2.15f);
                        break;
                    case 289:
                        SoulWake(Vermilion, 8, -.89f, .72f, 1.32f);
                        GroundInk(Vermilion, .96f, -1.21f, true);
                        SoulLens(Ember, .15f, .68f, true);
                        break;
                    case 290:
                        PetalCup(Orchid, .81f);
                        Plumes(Orchid, 17, .63f, 1.32f);
                        break;
                    case 292:
                        FiveSeats(.46f, -.28f);
                        break;
                    case 297:
                        Glow(.62f * Up, .37f, Ink(Pearl, .56f * Presence));
                        MirrorSweep();
                        break;
                    case 299:
                        GroundInk(Gold, 1.21f, .67f);
                        FlameWreath(24, 1.03f, .84f);
                        SoulWake(Ember, 4, 1.52f, .82f, .63f);
                        Shatter(Gold, 1.18f, 2.36f, 1.12f);
                        break;
                    case 314:
                        Shatter(Gold, .24f, .02f, 1.24f);
                        DriftBank(AmberDust, .77f, 1.47f, -.39f);
                        break;
                    case 315:
                        SoulWake(Gold, 4, -1.29f, .51f, -.87f);
                        FlameWreath(7, .29f, .47f);
                        break;
                    case 316:
                        Vault(Jade, 6, .52f, 1.38f);
                        DriftBank(Frost, .51f, 1.03f, .61f);
                        break;
                    case 318:
                        Fetters(Indigo, .63f);
                        SoulLens(Orchid, .65f, .51f, true);
                        break;
                    case 320:
                        DriftBank(Indigo, .69f, 1.31f, 2.52f);
                        SoulWake(Orchid, 5, 1.44f, .37f, .81f);
                        break;
                    case 322:
                        SoulWake(Indigo, 2, -1.32f, .72f, -.86f);
                        SoulLens(Orchid, .42f, .89f, true);
                        break;
                    case 323:
                        Vault(Orchid, 5, .41f, .84f);
                        SoulLens(Indigo, .57f, .61f, true);
                        break;
                    case 325:
                        Vault(Orchid, 11, .71f, 1.49f);
                        Shatter(Orchid, .22f, .29f, .94f);
                        break;
                    case 328:
                        Shatter(Gold, .86f, .03f, .49f);
                        SoulLens(Orchid, 1f, .48f, false);
                        break;
                    case 330:
                        Plumes(Indigo, 12, .87f, 1.06f);
                        SoulWake(Indigo, 2, -.87f, .73f, -1.08f);
                        break;
                    case 331:
                        DriftBank(Indigo, .63f, .42f, 2.37f);
                        SoulWake(Orchid, 3, 1.12f, .61f, .91f);
                        break;
                    case 333:
                        SoulWake(Frost, 6, -1.78f, .39f, .16f);
                        Shatter(Jade, .15f, .41f, .97f);
                        break;
                    case 335:
                        Shatter(Orchid, .6f, .01f, .53f);
                        Shatter(Frost, .67f, .19f, .72f);
                        break;
                    case 344:
                        Spring(1.16f);
                        Shatter(Frost, .31f, .19f, .93f);
                        break;
                    case 345:
                        MirrorSweep();
                        SoulWake(Frost, 2, .86f, .3f, .33f);
                        break;
                    case 351:
                        Talons(Gold, .16f);
                        SoulLens(Gold, .59f, .43f, false);
                        break;
                    case 355:
                        PetalCup(Jade, .52f);
                        SoulWake(Jade, 3, .87f, .39f, -.53f);
                        break;
                    case 356:
                        DriftBank(new Color(.33f, .23f, .36f), .71f, 1.37f, -.43f);
                        break;
                    case 358:
                        FlameWreath(9, .36f, 1.19f);
                        break;
                    case 359:
                        GroundInk(Gold, .75f, 0, true);
                        DriftBank(new Color(.25f, .29f, .09f), .98f, .7f, 1.24f);
                        Shatter(AmberDust, .26f, .12f, .84f);
                        break;
                    case 360:
                        Plumes(Orchid, 17, .71f, -.92f);
                        SoulLens(Gold, .69f, .58f, true);
                        break;
                    case 361:
                        Shatter(Ember, .32f, .03f, .86f);
                        FlameWreath(6, .55f, .42f);
                        break;
                    case 362:
                        ArcLock(3, .54f, .82f);
                        break;
                    case 365:
                        GroundInk(Frost, .94f, -.21f);
                        FiveSeats(.87f, .46f);
                        break;
                    case 367:
                        PetalCup(Orchid, .93f);
                        FiveSeats(.71f, .29f);
                        Plumes(Jade, 16, .86f, -.71f);
                        break;
                    case 373:
                        Spring(.53f);
                        break;
                    case 377:
                        Shatter(AmberDust, .16f, .11f, .69f);
                        GroundInk(Gold, .67f, .07f, true);
                        break;
                    case 381:
                        SoulWake(Jade, 3, .56f, .69f, 1.05f);
                        break;
                    case 385:
                        FlameWreath(13, .58f, .31f);
                        break;
                    case 388:
                        SoulLens(Jade, .86f, .71f, true);
                        SoulWake(Frost, 2, -1.12f, .42f, .74f);
                        break;
                    case 389:
                        PetalCup(Jade, .42f);
                        Plumes(Jade, 12, .49f, -.86f);
                        break;
                    case 397:
                        Vault(Gold, 9, .61f, 1.3f);
                        FlameWreath(17, .53f, .93f);
                        break;
                    case 400:
                        SoulWake(Gold, 2, -.71f, .51f, -.57f);
                        SoulWake(Frost, 2, .82f, .46f, .48f);
                        break;
                    case 401:
                        GroundInk(Frost, .91f, -.48f);
                        SoulWake(Frost, 3, -1.13f, .71f, -.74f);
                        SoulLens(Gold, .66f, .86f, true);
                        break;
                    case 404:
                        SoulWake(Jade, 4, 1.78f, .38f, .18f);
                        Plumes(Frost, 15, .63f, -1.4f);
                        break;
                    case 407:
                        Shatter(Gold, .37f, .03f, .48f);
                        break;
                    case 408:
                        PetalCup(Gold, .89f);
                        Shatter(Gold, .74f, .34f, 1.06f);
                        FlameWreath(14, .61f, .48f);
                        break;
                    case 409:
                        SoulWake(Ember, 3, .87f, .4f, .66f);
                        FlameWreath(6, .24f, .67f);
                        break;
                    case 411:
                        DriftBank(AmberDust, .68f, .38f, -1.43f);
                        break;
                    case 424:
                        Plumes(Orchid, 17, .56f, .91f);
                        Shatter(Pearl, .39f, .12f, .51f);
                        break;
                    case 570:
                        FiveSeats(.79f, -.74f);
                        Vault(Gold, 5, .61f, 1.07f);
                        break;
                }
            }
        }
    }
}
