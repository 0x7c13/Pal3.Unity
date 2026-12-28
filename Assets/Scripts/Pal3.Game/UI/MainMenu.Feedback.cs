// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using Core.Command.SceCommands;
    using Engine.Services;

    public sealed partial class MainMenu
    {
        // PAL3 ui/UISoundDefine.h
        private const string SfxOk = "wa001";
        private const string SfxPopup = "wa003";
        private const string SfxError = "wa004";
        private const string SfxEquip = "wa024";
        private const string SfxLineup = "wa028";
        private const string SfxLoad = "wa030";
        internal const string SfxSave = "wa029";

        internal static void PlayUiFeedbackSfx(string sfxName)
        {
            if (Pal3.Instance == null)
            {
                return;
            }

            Audio.AudioManager audio = ServiceLocator.GetExisting<Audio.AudioManager>();
            if (audio != null)
            {
                audio.RunWithUiFeedbackLifetime(() => Pal3.Instance.Execute(new PlaySfxCommand(sfxName, 1)));
            }
            else
            {
                Pal3.Instance.Execute(new PlaySfxCommand(sfxName, 1));
            }
        }
    }
}
