// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Battle
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    public sealed class BattleEffectRequest
    {
        public int GroupId
        {
            get;
        }

        public int? AbilityId
        {
            get;
        }

        public string Source
        {
            get;
        }

        public IReadOnlyList<string> Targets
        {
            get;
        }

        public BattleMovementPoint Origin
        {
            get;
        }

        public uint Seed
        {
            get;
        }

        public bool AbsoluteTime
        {
            get;
        }

        public float? ImpactSeconds
        {
            get;
        }

        public bool Area
        {
            get;
        }

        public bool UseTargetHomes
        {
            get;
        }

        public bool AnchorToReceiver
        {
            get;
        }

        public BattleEffectRequest(int groupId, string source, IEnumerable<string> targets, BattleMovementPoint origin, uint seed,
            bool absoluteTime = false, float? impactSeconds = null, bool area = false, bool useTargetHomes = false,
            int? abilityId = null, bool anchorToReceiver = false)
        {
            if (groupId < 0 || string.IsNullOrWhiteSpace(source))
                throw new ArgumentException("An effect needs a group and its owning combat actor.");
            GroupId = groupId;
            AbilityId = abilityId;
            Source = source;
            Targets = Array.AsReadOnly(targets?.ToArray() ?? Array.Empty<string>());
            Origin = origin;
            Seed = seed;
            AbsoluteTime = absoluteTime;
            ImpactSeconds = impactSeconds;
            Area = area;
            UseTargetHomes = useTargetHomes;
            AnchorToReceiver = anchorToReceiver;
        }
    }

    // Role bodies update before the original camera controller. An optional
    // stage presentation owner receives only completed (including resumed) frames.
    public interface IBattleStagePresentation
    {
        void AdvanceStage(double scaledSeconds, double absoluteSeconds);
    }

    public interface IBattleTimeScale
    {
        // Native slow-motion effects temporarily run the stage at a fraction of normal speed (0–1).
        float TimeScale
        {
            get;
        }
    }

    // Rendering can outlive the scripted action. Only directors that track
    // the distinction can release a stage before the effect handle expires.
    public interface IBattleEffectTasks
    {
        bool IsEffectBlocking(long handle);
    }

    // Formation changes and melee movement can move recipients before impact.
    public interface IBattleEffectTargets
    {
        void RefreshTargets(long handle);
    }

    // A purely visual tail still belongs to the session, but must never
    // delay a work marker that depends on the original group's lifetime.
    public interface IBattleEffectTails
    {
        bool HasVisualTail(long handle);
    }

    // The composition root supplies the original resource player. Advancing it
    // belongs to the fixed battle loop; rendering never determines work timing.
    public interface IBattleEffectDirector
    {
        long Start(BattleEffectRequest request);

        bool IsRunning(long handle);

        void Advance(long frame, float scaledSeconds, float unscaledSeconds);

        void Stop(long handle);
    }
}
