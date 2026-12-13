// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using GamePlay;
    using UnityEngine;
    using UnityEngine.InputSystem;

    internal enum FieldCursor
    {
        Normal,
        Talk,
        Check,
    }

    public sealed class CursorManager : IDisposable,
        ICommandExecutor<ActiveInputDeviceChangedNotification>
    {
        private readonly ITexture2D _normal;
        private readonly ITexture2D _talk;
        private readonly ITexture2D _check;

        internal FieldCursor Current
        {
            get; private set;
        }

        public CursorManager(GameResourceProvider gameResourceProvider)
        {
            Requires.IsNotNull(gameResourceProvider, nameof(gameResourceProvider));
            _normal = gameResourceProvider.GetCursorTexture("jt.tga");
            _talk = gameResourceProvider.GetCursorTexture("sb_s.tga");
            _check = gameResourceProvider.GetCursorTexture("sb_n.tga");
            Apply(FieldCursor.Normal);

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        internal void Update(PlayerGamePlayManager gameplay, bool allowHover)
        {
            FieldCursor next = FieldCursor.Normal;
            if (allowHover && Cursor.visible && Mouse.current is { enabled: true } mouse)
            {
                Vector2 point = mouse.position.ReadValue();
                if (point.x >= 0 && point.x < Screen.width && point.y >= 0 && point.y < Screen.height)
                    next = gameplay.GetFieldCursor(point);
            }
            if (Current != next)
                Apply(next);
        }

        private void Apply(FieldCursor cursor)
        {
            Current = cursor;
            ITexture2D texture = cursor switch
            {
                FieldCursor.Talk => _talk,
                FieldCursor.Check => _check,
                _ => _normal,
            };
            Cursor.SetCursor((texture ?? _normal)?.NativeObject as Texture2D, Vector2.zero, CursorMode.Auto);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            Cursor.visible = true;
            _normal?.Destroy();
            _talk?.Destroy();
            _check?.Destroy();
        }

        public void Execute(ActiveInputDeviceChangedNotification command)
        {
            if (command.Device is Gamepad or Joystick or Touchscreen)
            {
                if (Current != FieldCursor.Normal)
                    Apply(FieldCursor.Normal);
                Cursor.visible = false;
            }
            else if (command.Device == Mouse.current ||
                     command.Device == Pointer.current)
            {
                Cursor.visible = true;
            }
        }
    }
}