// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.MiniGameEditor
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Game.MiniGames;
    using MiniGames;
    using ResourceBrowser;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.SceneManagement;
    using UnityEngine.UI;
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
        private Camera _camera;
        private EventSystem _events;
        private TMP_FontAsset _font;
        private RenderTexture _target;
        private GameObject _pressed;
        private GameObject _dragged;
        private PointerEventData _pointer;
        private bool _disposed;

        internal string Result { get; private set; } = "运行中";
        internal RenderTexture Texture => _target;
        internal bool Running => Host?.Current != null;
        internal bool HasPointerCapture => _pressed != null || _dragged != null;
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
                var root = new GameObject("MiniGame Editor", typeof(Camera));
                root.hideFlags = HideFlags.HideAndDontSave;
                SceneManager.MoveGameObjectToScene(root, _scene);
                _camera = root.GetComponent<Camera>();
                _camera.enabled = false;
                _camera.scene = _scene;
                _camera.orthographic = true;
                _camera.orthographicSize = 300;
                _camera.nearClipPlane = .1f;
                _camera.farClipPlane = 10;
                _camera.cullingMask = 1 << 30;
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.backgroundColor = new Color(.055f, .075f, .1f);
                _camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
                _target = new RenderTexture(800, 600, 24) { name = "MiniGame Editor", hideFlags = HideFlags.HideAndDontSave };
                _target.Create();
                _camera.targetTexture = _target;
                var events = new GameObject("Private UI events");
                events.SetActive(false);
                events.hideFlags = HideFlags.HideAndDontSave;
                SceneManager.MoveGameObjectToScene(events, _scene);
                _events = events.AddComponent<EventSystem>();
                _events.enabled = false;
                // Keep this EventSystem out of the global active EventSystem list.
                events.SetActive(true);
                _font = TMP_FontAsset.CreateFontAsset(Resources.Load<Font>("Fonts/LXGWWenKai-Regular"));
                _font.name = "MiniGame Editor Font";
                _font.hideFlags = HideFlags.HideAndDontSave;
                _font.isMultiAtlasTexturesEnabled = true;
                var context = new MiniGameContext(State, State, options);
                context.AppraisalResult = value => State.Journal.Add($"Appraisal mask: {value}");
                context.TaskCompleted = id => State.Journal.Add($"Task completed: {id}");
                Host = new MiniGameRuntimeHost(Data, _font, _events, context, manual: true);
                Host.Attach = canvas =>
                {
                    canvas.hideFlags = HideFlags.HideAndDontSave;
                    SceneManager.MoveGameObjectToScene(canvas, _scene);
                };
                Host.Closed = (_, interrupted, callback) =>
                {
                    Result = interrupted ? "已中断" : "已结束";
                    State.Journal.Add($"{Result}; callback={callback}");
                };
                Open(kind);
                Canvas canvas = Screen.Canvas;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = _camera;
                canvas.planeDistance = 1;
                foreach (Transform child in canvas.GetComponentsInChildren<Transform>(true))
                    child.gameObject.layer = 30;
                // Raycast explicitly on editor pointer events, never through the game's input module.
                canvas.GetComponent<GraphicRaycaster>().enabled = false;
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
            Canvas.ForceUpdateCanvases();
            RenderPipeline.SubmitRenderRequest(_camera, new UniversalRenderPipeline.SingleCameraRequest { destination = _target });
        }

        // Screen coordinates are in the 800x600 target, with origin at bottom left.
        internal void Pointer(Vector2 position, bool down, bool up)
        {
            if (!Running || !Screen.IsReady)
                return;
            _pointer ??= new PointerEventData(_events) { button = PointerEventData.InputButton.Left };
            _pointer.delta = down ? Vector2.zero : position - _pointer.position;
            _pointer.position = position;
            var hits = new List<RaycastResult>();
            Screen.Canvas.GetComponent<GraphicRaycaster>().Raycast(_pointer, hits);
            GameObject hit = hits.Count == 0 ? null : hits[0].gameObject;
            _pointer.pointerCurrentRaycast = hits.Count == 0 ? default : hits[0];
            UpdatePointerHover(hit);
            if (_pointer.delta.sqrMagnitude > 0f || down)
                foreach (GameObject hovered in _pointer.hovered.ToArray())
                    ExecuteEvents.Execute(hovered, _pointer, ExecuteEvents.pointerMoveHandler);
            if (down)
            {
                _pointer.pressPosition = position;
                _pointer.dragging = false;
                _pointer.useDragThreshold = true;
                _pointer.pointerPressRaycast = _pointer.pointerCurrentRaycast;
                _pressed = ExecuteEvents.GetEventHandler<IPointerDownHandler>(hit);
                ExecuteEvents.Execute<IPointerDownHandler>(_pressed, _pointer, (handler, data) =>
                {
                    // Selectable would write to EventSystem.current. Keep the
                    // minigame press latch without changing global selection.
                    if (handler is MiniGameButton button)
                        button.HandlePointerPress((PointerEventData)data);
                    else if (handler is not Selectable)
                        handler.OnPointerDown((PointerEventData)data);
                });
                _dragged = ExecuteEvents.GetEventHandler<IDragHandler>(hit);
                _pointer.pointerDrag = _dragged;
                ExecuteEvents.Execute(_dragged, _pointer, ExecuteEvents.initializePotentialDrag);
            }
            else if (!up && _dragged != null && _pointer.delta.sqrMagnitude > 0f)
            {
                if (!_pointer.dragging && (!_pointer.useDragThreshold ||
                    (position - _pointer.pressPosition).sqrMagnitude >= _events.pixelDragThreshold * _events.pixelDragThreshold))
                {
                    ExecuteEvents.Execute(_dragged, _pointer, ExecuteEvents.beginDragHandler);
                    _pointer.dragging = true;
                }
                if (_pointer.dragging)
                    ExecuteEvents.Execute(_dragged, _pointer, ExecuteEvents.dragHandler);
            }
            if (up || (_dragged == null && _pressed != null && !down && hit != _pressed && !IsChild(hit, _pressed)))
            {
                GameObject pressed = _pressed;
                _pressed = null;
                ExecuteEvents.Execute<IPointerUpHandler>(pressed, _pointer, (handler, data) =>
                {
                    if (handler is not Selectable)
                        handler.OnPointerUp((PointerEventData)data);
                });
                if (_pointer.dragging)
                    ExecuteEvents.Execute(_dragged, _pointer, ExecuteEvents.endDragHandler);
                else if (up && IsChild(hit, pressed))
                    ExecuteEvents.Execute(pressed, _pointer, ExecuteEvents.pointerClickHandler);
                _dragged = null;
                _pointer.pointerDrag = null;
                _pointer.dragging = false;
            }
        }

        internal void PointerLeave()
        {
            if (_pointer == null)
                return;
            _pointer.pointerCurrentRaycast = default;
            UpdatePointerHover(null);
        }

        private void UpdatePointerHover(GameObject hit)
        {
            GameObject previous = _pointer.pointerEnter;
            if (previous == hit)
                return;
            Transform common = hit != null ? hit.transform : null;
            while (common != null && (previous == null || !previous.transform.IsChildOf(common)))
                common = common.parent;
            for (Transform node = previous != null ? previous.transform : null; node != null && node != common; node = node.parent)
                ExecuteEvents.Execute(node.gameObject, _pointer, ExecuteEvents.pointerExitHandler);
            _pointer.pointerEnter = hit;
            for (Transform node = hit != null ? hit.transform : null; node != null && node != common; node = node.parent)
                ExecuteEvents.Execute(node.gameObject, _pointer, ExecuteEvents.pointerEnterHandler);
            _pointer.hovered.Clear();
            for (Transform node = hit != null ? hit.transform : null; node != null; node = node.parent)
                _pointer.hovered.Add(node.gameObject);
        }

        private static bool IsChild(GameObject item, GameObject parent) => item != null && parent != null && item.transform.IsChildOf(parent.transform);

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
                if (_font != null)
                {
                    foreach (Texture2D atlas in _font.atlasTextures)
                        if (atlas != null)
                            Object.DestroyImmediate(atlas);
                    if (_font.material != null)
                        Object.DestroyImmediate(_font.material);
                    Object.DestroyImmediate(_font);
                }
                ResourcePreviewScene.Close(_scene);
                Data?.Dispose();
            }
        }
    }
}
