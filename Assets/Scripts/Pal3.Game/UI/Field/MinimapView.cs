// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Field
{
    using System;
    using UnityEngine;

    internal sealed class MinimapView : IDisposable
    {
        internal const float OpeningDuration = FieldHud.MapOpeningDuration;

        private readonly FieldHud _hud;
        private readonly Action _toggle;
        private bool _expanded;

        internal FieldHudButton Probe => _hud.Compass;

        internal bool Expanded => _expanded;

        internal float OpeningProgress => _hud.MapOpeningProgress;

        internal bool DrawMap
        {
            get; private set;
        }

        internal MinimapView(Action toggle, FieldHud hud)
        {
            _hud = hud;
            _toggle = toggle;
            Probe.Clicked += _toggle;
            Update(0, false, 0, 0);
        }

        internal void Toggle() => _expanded = !_expanded;

        internal void Update(float deltaTime, bool available, float cameraYaw, float playerYaw, bool followCamera = false)
        {
            DrawMap = _hud.UpdateMap(deltaTime, available, _expanded, cameraYaw, playerYaw, followCamera);
        }

        public void Dispose()
        {
            Probe.Clicked -= _toggle;
            Probe.Enable(false);
        }
    }
}
