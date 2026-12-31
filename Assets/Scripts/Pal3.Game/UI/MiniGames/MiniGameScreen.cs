// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using Data;
    using UI.Toolkit;
    using UnityEngine.UIElements;
    using UI;
    using UnityEngine;
    using Object = UnityEngine.Object;

    internal sealed class MiniGameScreen : IDisposable
    {
        private readonly MiniGameRuntimeHost _host;
        private readonly GameObject _previousSelection;
        private readonly List<IDisposable> _owned = new();
        private readonly GameObject _owner;
        private readonly int _openedFrame;
        private MenuAssetCache _art;
        private int _manualFrames;
        internal MiniGameInput Input;

        internal MiniGameContext Context => _host.Context;
        internal global::Pal3.MiniGames.MiniGameOptions Options => Context.Options;
        internal global::Pal3.MiniGames.MiniGameRandom Random => _host.Random;
        internal GameObject PreviousSelection => _previousSelection;

        private bool _closed;
        private Vector2 _heldDirection;
        internal readonly MiniGameHud Hud;

        internal VisualElement Root => Hud.Stage;

        internal readonly VisualElement Board;
        internal readonly Label Status;

        internal Vector2 BoardSize { get; private set; } = new(760, 360);

        internal void SizeBoard(Vector2 size)
        {
            BoardSize = size;
            Center(Board, Vector2.zero, size);
        }

        internal static void Center(VisualElement element, Vector2 position, Vector2 size)
        {
            element.style.left = element.style.top = Length.Percent(50);
            element.style.width = size.x;
            element.style.height = size.y;
            element.style.translate = new Translate(position.x - size.x / 2, -position.y - size.y / 2);
        }

        internal void ShowReadout(Rect rect, int font, bool plaque = false)
        {
            Status.EnableInClassList("plaque", plaque);
            Status.style.fontSize = font;
            Status.style.display = DisplayStyle.Flex;
            MenuScreen.Place(Status, rect.x, rect.y, rect.width, rect.height);
        }

        internal void HideReadout() => Status.style.display = DisplayStyle.None;

        internal Action<float> Tick;
        internal Action<float> PrepareInput;
        internal Action Primary;
        internal Action Cancel;
        internal Action<Vector2> Point;
#if PAL3
        internal Action<Vector2> PointerMoved;
        internal Action PointerLeft;
#endif
        internal Action<bool> Closing;
        internal Action HeldInputCleared;
        internal Func<bool> IgnorePointerPress;

        internal string Name => _owner.name;

        internal bool IsOpen => !_closed;
        internal bool IsManual => _host.Manual;

        // The independent editor renders to its own 800 x 600 target, even
        // before the preview camera is attached. Game View may be a different size.
        internal Vector2Int ViewportPixels
        {
            get
            {
                var target = Hud.Panel.targetTexture;
                return target != null
                    ? new Vector2Int(target.width, target.height)
                    : new Vector2Int(Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height));
            }
        }

        internal bool IsInputBlocked => _host.IsInputBlocked?.Invoke() == true;

        internal MiniGameInput SampleDevices() => IsInputBlocked ? default : MiniGameInput.Devices();

        internal bool CanAcceptInput => IsOpen && IsReady && !IsInputBlocked;
        internal int InputFrame => _host.Manual ? _manualFrames : Time.frameCount;
        internal bool IsReady => _host.Manual ? _manualFrames > 1 : Time.frameCount > _openedFrame + 1;
        internal MiniGameData Resources => _host.Resources;
        internal MenuAssetCache Art => _art ??= Own(new MenuAssetCache(Resources.Catalog));

        internal MiniGameScreen(MiniGameRuntimeHost host, string title)
        {
            _host = host;
            _previousSelection = host.Events?.currentSelectedGameObject;
            _openedFrame = Time.frameCount;
            _owner = new GameObject(title);
            _host.Attach(_owner);
            Hud = Own(new MiniGameHud("Challenge HUD", 101, _owner.transform));
            Hud.Root.style.backgroundColor = new Color(.035f, .08f, .14f);
            Board = MenuPage.Box(Root, default);
            SizeBoard(BoardSize);
            Board.pickingMode = PickingMode.Position;
            Status = MiniGameHud.Caption(Root, "", new Rect(20, 55, 760, 58), 20);
            Status.enableRichText = true;
            Status.AddToClassList("message");
            Vector2 PointOnBoard(Vector2 p) => new(p.x - BoardSize.x / 2, BoardSize.y / 2 - p.y);
            Board.RegisterCallback<PointerDownEvent>(e =>
            {
                if (CanAcceptInput && e.button == 0)
                    Point?.Invoke(PointOnBoard(e.localPosition));
            });
#if PAL3
            Board.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (CanAcceptInput)
                    PointerMoved?.Invoke(PointOnBoard(e.localPosition));
            });
            Board.RegisterCallback<PointerLeaveEvent>(_ => PointerLeft?.Invoke());
#endif
            var driver = _owner.AddComponent<MiniGameDriver>();
            driver.IsExternallyPaused = () => IsInputBlocked;
            driver.Step = delta =>
            {
                if (!_host.Manual)
                {
                    Advance(delta, SampleDevices());
                }
            };
            driver.ResumeStep = () =>
            {
                if (!_host.Manual)
                {
                    Advance(0f, default);
                }
            };
            driver.Paused = ClearHeldInputs;
            host.Events?.SetSelectedGameObject(null);
        }

        internal void UseWorldView()
        {
            Hud.Root.style.backgroundColor = Color.clear;
            Board.style.display = DisplayStyle.None;
            HideReadout();
        }

        internal VisualElement Button(string text, Vector2 position, Action action, float width = 155)
        {
            return Hud.ActionButton(text, new Rect(400 + position.x - width / 2, 278 - position.y, width, 44),
                () => CanAcceptInput && IgnorePointerPress?.Invoke() != true, action, parent: Root);
        }

        internal VisualElement DirectionButton(string text, Vector2 position, Vector2 direction, float width = 62, Action released = null)
        {
            return Hud.ActionButton(text, new Rect(400 + position.x - width / 2, 278 - position.y, width, 44),
                () => CanAcceptInput, null, down =>
                {
                    _heldDirection = down ? direction : Vector2.zero;
                    if (!down)
                        released?.Invoke();
                }, Root);
        }

        internal Vector2 Direction
        {
            get
            {
                if (IsInputBlocked)
                {
                    ClearHeldInputs();
                    return Vector2.zero;
                }

                return Vector2.ClampMagnitude(_heldDirection + Input.Direction, 1);
            }
        }

        internal void ClearHeldInputs()
        {
            Hud.Cancel();
            _heldDirection = Vector2.zero;
            Input = default;
            HeldInputCleared?.Invoke();
        }

        internal IDisposable PlayLoop(string name)
        {
            IDisposable sound = Context.LoopSound?.Invoke(name);
            if (sound != null)
                Own(sound);
            return sound;
        }

        internal void PlayMusic(string name)
        {
            IDisposable music = Context.Music?.Invoke(name);
            if (music != null)
                Own(music);
        }

        internal T Own<T>(T resource) where T : IDisposable
        {
            _owned.Add(resource);
            return resource;
        }

        internal void Advance(float deltaTime, MiniGameInput input)
        {
            if (_closed)
                return;
            if (IsInputBlocked)
            {
                ClearHeldInputs();
                return;
            }
            Hud.Fit();
            Input = input;
            _manualFrames++;
            if (!IsReady)
                return;
            PrepareInput?.Invoke(deltaTime);
            if (_closed)
                return;
            if (input.Cancel)
                Cancel?.Invoke();
            if (_closed)
                return;
            if (input.Primary)
                Primary?.Invoke();
            if (!_closed)
                Tick?.Invoke(deltaTime);
        }

        internal static void DestroyOwned(Object target)
        {
            if (target == null)
                return;
            if (Application.isPlaying)
                Object.Destroy(target);
            else
                Object.DestroyImmediate(target);
        }

        public void Dispose() => Close(interrupted: true);

        internal void Close(bool interrupted = false, uint callback = 0)
        {
            if (_closed)
                return;
            _closed = true;
            var failures = new List<Exception>();
            void Release(Action action)
            {
                try
                {
                    action();
                }
                catch (Exception error) { failures.Add(error); }
            }
            Release(() => Closing?.Invoke(interrupted));
            _owner.SetActive(false);
            for (int index = _owned.Count - 1; index >= 0; index--)
                Release(_owned[index].Dispose);
            if (Application.isPlaying)
                Object.Destroy(_owner);
            else
                Object.DestroyImmediate(_owner);
            Release(() => _host.Finish(this, interrupted, callback));
            if (failures.Count > 0)
                throw new AggregateException("Minigame cleanup failed.", failures);
        }
    }

    internal sealed class MiniGameDriver : MonoBehaviour
    {
        internal const float MaxLiveStepSeconds = 0.1f;

        internal Action<float> Step;
        internal Action ResumeStep;
        internal Action Paused;
        internal Func<bool> IsExternallyPaused;
        private bool _paused;
        private bool _externallyPaused;
        private bool _resetNextStep;

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
                Paused?.Invoke();
        }

        internal void OnApplicationPause(bool paused)
        {
            _paused = paused;
            if (paused)
            {
                _resetNextStep = true;
                Paused?.Invoke();
            }
        }

        private void Update() => Pump(Time.unscaledDeltaTime, Time.maximumDeltaTime);

        internal void Pump(float unscaledDeltaTime, float maximumDeltaTime)
        {
            bool externallyPaused = IsExternallyPaused?.Invoke() == true;
            if (externallyPaused)
            {
                if (!_externallyPaused)
                {
                    _externallyPaused = true;
                    _resetNextStep = true;
                    Paused?.Invoke();
                }

                return;
            }

            if (_externallyPaused)
            {
                _externallyPaused = false;
                _resetNextStep = true;
            }

            if (_paused)
                return;

            if (_resetNextStep)
            {
                _resetNextStep = false;
                if (ResumeStep != null)
                {
                    ResumeStep();
                }
                else
                {
                    Step?.Invoke(0f);
                }

                return;
            }

            float maxStep = maximumDeltaTime > 0f
                ? Mathf.Min(maximumDeltaTime, MaxLiveStepSeconds)
                : MaxLiveStepSeconds;
            float delta = float.IsFinite(unscaledDeltaTime)
                ? Mathf.Clamp(unscaledDeltaTime, 0f, maxStep)
                : 0f;
            Step?.Invoke(delta);
        }
    }

}
