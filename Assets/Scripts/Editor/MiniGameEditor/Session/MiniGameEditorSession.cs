// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.MiniGameEditor
{
    using System;
    using Game.MiniGames;
    using MiniGames;
    using ResourceBrowser;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UIElements;
    using UnityEngine.SceneManagement;
    using Object = UnityEngine.Object;

    // The owner of one preview scene, catalog, canvas, font and sandbox snapshot.
    // Does not boot Pal3, enter Play Mode, register commands or read/write game saves.
    internal sealed class MiniGameEditorSession : IDisposable
    {
        internal readonly MiniGameSandboxState State;
        internal readonly MiniGameGhostProgress GhostProgress = new();
        internal readonly MiniGameRuntimeHost Host;
        internal readonly MiniGameData Data;
        private Scene _scene;
        private RenderTexture _target;
        private VisualElement _pressed;
        private Vector2 _lastPoint;
        private bool _disposed;

        internal string Result { get; private set; } = "运行中";
        internal RenderTexture Texture => _target;
        internal bool Running => Host?.Current != null;
        internal bool HasPointerCapture => _pressed != null;
        internal MiniGameScreen Screen => Host.Current;

        internal MiniGameEditorSession(string dataRoot, int codepage, MiniGameKind kind,
            MiniGameOptions options, int money = 500000, int health = 50)
        {
            if (Application.isPlaying)
                throw new InvalidOperationException("Exit Play Mode before starting an independent minigame session.");
            options.Validate();
            try
            {
                Data = new MiniGameData(dataRoot, codepage);
#if PAL3A
                string[] names = { "南宫煌", "温慧", "王蓬絮", "星璇", "雷元戈" };
#elif PAL3
                string[] names = { "景天", "雪见", "龙葵", "紫萱", "长卿" };
#endif
                State = new MiniGameSandboxState(Data.GetGameItemInfos().Keys, names, money, health);
                _scene = ResourcePreviewScene.Create("MiniGame Editor");
                _target = new RenderTexture(1600, 1200, 24) { name = "MiniGame Editor", hideFlags = HideFlags.HideAndDontSave };
                _target.Create();
                var context = new MiniGameContext(State, State, options);
                context.AppraisalResult = value => State.Journal.Add($"Appraisal mask: {value}");
                context.TaskCompleted = id => State.Journal.Add($"Task completed: {id}");
                Host = new MiniGameRuntimeHost(Data, null, context, manual: true);
                Host.Attach = owner =>
                {
                    owner.hideFlags = HideFlags.HideAndDontSave;
                    SceneManager.MoveGameObjectToScene(owner, _scene);
                };
                Host.Closed = (_, interrupted, callback) =>
                {
                    Result = interrupted ? "已中断" : "已结束";
                    State.Journal.Add($"{Result}; callback={callback}");
                };
                Open(kind);
                Screen.Hud.Panel.targetTexture = _target;
                Screen.Hud.Panel.clearColor = true;
                Screen.Hud.Fit();
                Screen.Advance(0, default);
                Screen.Advance(0, default);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void Open(MiniGameKind kind)
        {
#if PAL3
            switch (kind)
            {
                case MiniGameKind.Appraisal:
                    AppraisalSession.Open(Host);
                    break;
                case MiniGameKind.Fly:
                    FlySession.Open(Host);
                    break;
                case MiniGameKind.Encamp:
                    EncampSession.Open(Host, Host.Context.Options.EncampDirection);
                    break;
                case MiniGameKind.Ski:
                    SkiSession.Open(Host);
                    break;
                case MiniGameKind.Sailing:
                    Host.Open("行船 · 独立测试", screen => screen.Own(new SailingPreviewSession(screen)));
                    break;
                default:
                    throw new NotSupportedException("Switch Variant to PAL3A for ghost hunting.");
            }
#elif PAL3A
            if (kind != MiniGameKind.GhostHunt)
                throw new NotSupportedException("Switch Variant to PAL3 for this minigame.");
            Host.Open("捉鬼 · 独立测试", screen => screen.Own(new GhostHuntRound(screen, State, GhostProgress)));
#endif
        }

        internal void Advance(float delta, MiniGameInput input)
        {
            if (!float.IsFinite(delta) || delta < 0 || delta > .25f)
                throw new ArgumentOutOfRangeException(nameof(delta));
            Screen?.Advance(delta, input);
        }

        internal void Render()
        {
            if (!Running || _disposed)
                return;
            Screen.Hud.Root.MarkDirtyRepaint();
            UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
        }

        internal void Pointer(Vector2 position, bool down, bool up, Vector2? scroll = null)
        {
            if (!Running || !Screen.IsReady || Screen.Root.panel is not { } panel)
                return;

            Vector2 point = new(position.x, 600 - position.y);
            VisualElement target = panel.GetCapturingElement(PointerId.mousePointerId) as VisualElement
                ?? panel.Pick(point) ?? Screen.Root;
            if (down)
                _pressed = target;

            var input = new Event
            {
                type = scroll.HasValue ? EventType.ScrollWheel : down ? EventType.MouseDown : up ? EventType.MouseUp : EventType.MouseMove,
                mousePosition = point,
                delta = scroll ?? (down ? Vector2.zero : point - _lastPoint),
                button = 0
            };
            if (!scroll.HasValue)
                _lastPoint = point;
            using EventBase evt = scroll.HasValue ? WheelEvent.GetPooled(input)
                : down ? PointerDownEvent.GetPooled(input)
                : up ? PointerUpEvent.GetPooled(input) : PointerMoveEvent.GetPooled(input);
            if (up)
                _pressed = null;
            // Keep the offscreen panel hit when the editor dispatches a synthetic pointer event.
            evt.target = target;
            target.SendEvent(evt);
        }

        internal void PointerLeave() => Pointer(new Vector2(-1, -1), false, false);

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            try
            {
                Host?.Dispose();
            }
            finally
            {
                if (_target != null)
                {
                    _target.Release();
                    Object.DestroyImmediate(_target);
                }
                ResourcePreviewScene.Close(_scene);
                Data?.Dispose();
            }
        }
    }
}
