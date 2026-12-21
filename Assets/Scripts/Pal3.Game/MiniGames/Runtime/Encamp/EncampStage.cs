// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using Core.Primitives;
    using Engine.Extensions;
    using UnityEngine;

    internal sealed class EncampStage : IDisposable
    {
        private static readonly string[] ActorNames = { "101", "104", "105", "107", "102" };
        private static readonly GameBoxVector3[] Seats =
        {
            new(106, 0, -204), new(4, 0, -167), new(-89, 0, -196),
            new(-86, 0, -276), new(89, 0, -270)
        };

        private static readonly float[] SeatYaw = { 256, 170, 116, 80, 288 };

        private readonly MiniGameModelStage _stage;
        private readonly MiniGameModelStage.Character[] _actors = new MiniGameModelStage.Character[5];
        private readonly bool[] _visible = new bool[5];
        private bool _disposed;

        internal EncampStage(MiniGameScreen screen, int direction, int[] members, float actorEmissiveFactor = .7f)
        {
            if (screen == null)
                throw new ArgumentNullException(nameof(screen));
            if (direction is < 0 or > 3)
                throw new ArgumentOutOfRangeException(nameof(direction));
            if (members == null)
                throw new ArgumentNullException(nameof(members));
            if (!float.IsFinite(actorEmissiveFactor) || actorEmissiveFactor is < 0 or > 1)
                throw new ArgumentOutOfRangeException(nameof(actorEmissiveFactor));
            var party = new HashSet<int>();
            foreach (int member in members)
            {
                if (member is < 0 or > 4)
                    throw new ArgumentOutOfRangeException(nameof(members));
                party.Add(member);
            }

            try
            {
                _stage = new MiniGameModelStage(screen, fullViewport: true, matchScreenResolution: true);
                _stage.InitializeEncamp(direction);
                for (int index = 0; index < _actors.Length; index++)
                {
                    // Native creates all five actors; m_inteam selects fixed seats,
                    // rather than packing the current formation into fewer places.
                    _stage.RequireEncampCharacterTextures(ActorNames[index], "c09");
                    var actor = _stage.AddCharacter(ActorNames[index], "c09", null);
                    _actors[index] = actor;
                    // Native MV3 vertices are short/64 in GameBox units. The
                    // shared renderer divides shorts by1270; correct only this
                    // camp instance to the original /64/20 physical dimensions.
                    actor.Root.transform.localScale = Vector3.one *
                        (UnityPrimitivesConvertor.GameBoxMv3UnitToUnityUnit /
                        (64f * UnityPrimitivesConvertor.GameBoxUnitToUnityUnit));
                    actor.Root.transform.localPosition = Seats[index].ToUnityPosition();
                    actor.Root.transform.localRotation = new GameBoxVector3(0, SeatYaw[index], 0).ToUnityQuaternion();
                    _visible[index] = party.Contains(index);
                    MiniGameModelStage.SetVisible(actor.Root, _visible[index]);
                    _stage.ApplyEncampActorGain(actor, actorEmissiveFactor);
                    _stage.SetEncampObjectOrder(actor.Root, 3100 + index * 10);
                }
                _stage.CompleteEncampSetup();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void Advance(float delta)
        {
            if (_disposed)
                return;
            if (!float.IsFinite(delta) || delta < 0)
                throw new ArgumentOutOfRangeException(nameof(delta));
            for (int index = 0; index < _actors.Length; index++)
            {
                if (!_visible[index])
                    continue;
                // The original model loops and synthesizes OVER even when the
                // MV3 has no authored events. Poll after sampling, as sys.Update.
                _actors[index].SampleNativeLoop(delta);
                _actors[index].ConsumeEvent("over");
            }
            _stage.AdvanceEncampFire(delta);
        }

        internal void Render()
        {
            if (!_disposed)
                _stage.RenderEncamp();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_stage == null)
                return;
            try
            {
                _stage.ClearEncamp();
            }
            finally
            {
                _stage.Dispose();
            }
        }
    }
}
#endif
