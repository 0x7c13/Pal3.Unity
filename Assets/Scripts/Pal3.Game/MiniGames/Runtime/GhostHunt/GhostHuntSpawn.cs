// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using Core.Primitives;

    // Native 5168EE / 5169F6 / 516FEE. All positions remain in native GB.
    internal sealed class GhostHuntSpawn
    {
        private readonly Func<int> _next;
        private readonly Func<int, int, byte> _rawDistance;
        private readonly Func<int, int, GameBoxVector3> _tileCenter;
        private readonly Func<GameBoxVector3, GameBoxVector3, double> _nativeDistance;
        private readonly IReadOnlyList<GameBoxVector3> _fixedPositions;
        private readonly int _width;
        private readonly int _height;
        private readonly float _exclusion;

        internal static readonly (int X, int Y)[] Starts =
        {
            (72, 7), (89, 97), (203, 99), (6, 182), (181, 212), (107, 271),
        };

        internal GhostHuntSpawn(int width, int height, Func<int> next,
            Func<int, int, byte> rawDistance, Func<int, int, GameBoxVector3> tileCenter,
            IReadOnlyList<GameBoxVector3> fixedPositions, float freeRangeL,
            Func<GameBoxVector3, GameBoxVector3, double> nativeDistance)
        {
            // Preconditions for a valid NAV, not native retry or fallback rules.
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException();
            }
            _width = width;
            _height = height;
            _next = next;
            _rawDistance = rawDistance;
            _tileCenter = tileCenter;
            _fixedPositions = fixedPositions;
            _exclusion = freeRangeL;
            _nativeDistance = nativeDistance;
        }

        // 410977 supplies role +60C, normally clamped to 2..6.
        internal GameBoxVector3 CreateCandidate(int clearance) => Candidate(clearance);

        // Start and recovery use the independent fixed clearance of 3.
        internal GameBoxVector3 StartOrRespawnCandidate() => Candidate(3);

        private GameBoxVector3 Candidate(int clearance)
        {
            // Equivalent draw order to native tail-result recursion. No attempt
            // cap, free-list, dynamic owner predicate or actor exclusion exists.
            while (true)
            {
                int x = _next() % _width;
                int y = _next() % _height;
                if (_rawDistance(x, y) < clearance)
                {
                    continue;
                }
                GameBoxVector3 position = _tileCenter(x, y);
                bool reject = false;
                foreach (GameBoxVector3 fixedPosition in _fixedPositions)
                {
                    // FCOM / FNSTSW / SAHF / JB also rejects unordered values.
                    if (!(_nativeDistance(position, fixedPosition) >= _exclusion))
                    {
                        reject = true;
                        break;
                    }
                }
                if (reject)
                {
                    continue;
                }
                // Native successful candidates call GetTilePosition twice.
                return _tileCenter(x, y);
            }
        }

        internal (int Player, int Boss) ExactStart(int ordinaryCount, bool bossTemplatePresent,
            Action<GameBoxVector3> createBoss, Action<int, int, GameBoxVector3> createOrdinary,
            Action beforePlayerPlacement, Action<int, (int X, int Y)> placePlayer,
            Action<int, (int X, int Y)> placeBoss)
        {
            if (bossTemplatePresent)
            {
                createBoss(StartOrRespawnCandidate());
            }
            for (int i = 0; i < ordinaryCount; i++)
            {
                int type = _next() % 3 + 1;
                GameBoxVector3 position = StartOrRespawnCandidate();
                createOrdinary(i, type, position);
            }
            // Owner performs control/camera work here. Every callback can itself
            // consume the same CRT; remaining draws must not be precomputed.
            beforePlayerPlacement();
            int player = _next() % 6;
            placePlayer(player, Starts[player]);
            int boss;
            do
            {
                boss = _next() % 6;
            }
            while (boss == player);
            placeBoss(boss, Starts[boss]);
            return (player, boss);
        }
    }
}
#endif
