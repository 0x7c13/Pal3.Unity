// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using Engine.Services;

    public sealed partial class MainMenu
    {
        internal bool IsMedicinePresenting
        {
            get
            {
#if PAL3
                return _party is UI.Services.ServiceScreen { IsPresenting: true };
#elif PAL3A
                return false;
#endif
            }
        }

        internal void CancelMedicineForStateChange() => CancelMedicinePresentation();

        private void CancelMedicinePresentation()
        {
#if PAL3
            if (_party is UI.Services.ServiceScreen screen)
                screen.CancelMedicine();
#endif
        }

#if PAL3
        internal void PresentMedicine(Func<(bool committed, bool succeeded, string feedback)> attempt, Action returnToCrafting)
        {
            if (IsMedicinePresenting || _serviceSection != MenuSection.Crafting)
                return;
            if (_party is UI.Services.ServiceScreen screen)
            {
                var result = attempt();
                System.Collections.IEnumerator audio = null;
                if (result.committed)
                    ServiceLocator.GetExisting<Audio.AudioManager>()?.BeginUiFeedbackPlayback("wa025", _partyResources.GetSfxFilePath("wa025"), null, null, out audio);
                screen.PresentMedicine(result, returnToCrafting, sound => PlayUiFeedbackSfx(sound), audio);
            }
        }
#endif
    }
}
