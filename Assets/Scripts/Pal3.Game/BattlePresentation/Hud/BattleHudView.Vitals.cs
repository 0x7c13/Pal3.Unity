// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using Battle;

    public sealed partial class BattleHudView
    {
        private BattleHudVitalDisplay _vitalDisplay = new();

        internal void UseVitalDisplay(BattleHudVitalDisplay display) => _vitalDisplay = display;

        internal void SuspendVitalDisplay() => _vitalDisplay.Suspend(_battle);

        // Call exactly once from the host's UI update, never from IMGUI events.
        public void AdvanceVitalDisplay(BattleSession battle, float uiSeconds, bool visible = true) =>
            _vitalDisplay.Advance(battle, uiSeconds, visible);
    }
}
