// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;

    public sealed partial class MainMenu
    {
        internal void RenderWishPoolChoices(Action back, IEnumerable<(string Text, Action Select)> choices)
        {
            var data = new UI.Services.ServiceMenu { Page = MenuSection.Dialog, Title = T("许愿池", "許願池"), Back = back, Transparent = true };
            foreach (var row in choices)
                data.Add(row.Text, "Coins", row.Select);
            ShowService(data);
        }
    }
}
#endif
