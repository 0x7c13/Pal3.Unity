// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using global::Pal3.ResourceBrowser;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;
    using static ExhibitLight;

    internal sealed partial class CatalogueScreen
    {
        private VisualElement _stage;
        private VisualElement _glass;
        private VisualElement _banner;
        private Label _bannerTitle;
        private Label _bannerName;
        private Image _halo;
        private Image _pool;
        private Image _aura;
        private Image _figure;
        private Image _outline;
        private VisualElement _backlight;
        private VisualElement _forelight;
        private VisualElement _flight;
        private Image _incoming;
        private ResourceModelPreview _model;
        private CatalogueEntry _loaded;
        private Material _revealMaterial;
        private RenderTexture _silhouette;
        private Bounds _modelBounds;
        private float _floorOffset;
        private float _diameter;
        private float _centerY;
        private float _stageTime;
        private float? _loadAt;
        private bool _waitingForCatalog;
        private float _start;
        private float _revealAt = -1;
        private float _arrivalAt = -1;
        private float _enlarge;
        private float _zoom;
        private float _pitch;
        private float _yaw;
        private float _spin;
        private float _lastDragAt;
        private float _nextFrame;
        private int _renderSide;
        private (float Yaw, float Pitch, float Zoom) _renderedPose;
        private float _pinch;

        private const float MaxCameraZoom = 1.17f;

        private float CameraZoom => Mathf.Min(_zoom, MaxCameraZoom);

        private bool Revealing => _revealAt >= 0;

        private void BuildStage(float w, float h, float centerY)
        {
            _diameter = _portrait ? Mathf.Min(w, 2 * centerY - 158 * U) : Mathf.Min(736 * U, (w - _column * 2) * 1.14f);
            _centerY = centerY;
            float d = _diameter;
            float r = d / 2;
            _stage = Box(_body, new Rect(w / 2 - r, centerY - r, d, d));
            _aura = StageArt(_stage, "Glow", r, r, d, Accent);
            _halo = StageArt(_stage, "Halo", r, r, .855f * d, Gold);
            _halo.style.opacity = .54f;
            var floor = Box(_stage, new Rect(0, .33f * d, d, d));
            floor.style.scale = new Scale(new Vector2(1, .214f));
            StageArt(floor, "Glow", r, r, .96f * d, Accent);
            _pool = StageArt(floor, "Pool", r, r, .83f * d, Accent);
            _backlight = Box(_stage, new Rect(0, 0, d, d));
            _backlight.generateVisualContent += DrawOrbit;
            float modelSize = Monster ? d : d * .5f;
            var frame = new Rect(r - modelSize / 2, r - modelSize / 2, modelSize, modelSize);
            _figure = Add(_stage, new Image { image = _figure?.image }, frame);
            _renderedPose = default;
            _outline = Add(_stage, new Image(), frame);
            _forelight = Box(_stage, new Rect(0, 0, d, d));
            _forelight.generateVisualContent += DrawOrbit;
            _glass = HitBox(_body, Rect.zero, ActionId.Stage, style: null);
            _inspect = HitBox(_body, new Rect(w / 2 - 166 * U, centerY + .396f * d, 332 * U, 58 * U), ActionId.Inspect);
            Icon(_inspect, "Inspect", 89 * U, 29 * U, 24 * U, Gold);
            Center(_inspect, T("全屏鉴赏", "全屏鑑賞"), 187 * U, 29 * U, 188 * U, 58 * U, 1.18f, "gold");
            _banner = Box(_body, new Rect(0, h * .795f, w, 122 * U));
            var shade = StageArt(_banner, "Glow", w / 2, 52 * U, 674 * U, new Color(0, .01f, .03f, .89f));
            shade.style.scale = new Scale(new Vector2(1, .32f));
            for (int i = -1; i <= 1; i += 2)
            {
                float x = w / 2 + i * 113 * U;
                Diamond(_banner, x, 22 * U, 8 * U, Gold);
                Box(_banner, new Rect(i == 1 ? x : x - 91 * U, 22 * U, 91 * U, 1), "underline");
            }
            _bannerTitle = Center(_banner, "", w / 2, 22 * U, w, 40 * U, 1.17f, "collection-banner");
            _bannerName = Center(_banner, "", w / 2, 78 * U, w, 72 * U, 2.15f, "collection-banner");
            _banner.visible = false;
            _enlarge = _full ? 1 : 0;
        }

        private void LoadModel(bool defer = false)
        {
            if (_loaded != null && _loaded == Current)
            {
                _nextFrame = 0;
                return;
            }
            ReleaseModel();
            _figure.Clear();
            _figure.style.translate = StyleKeyword.Null;
            _floorOffset = _flightFloorOffset = 0;
            _figure.RemoveFromClassList("missing-model");
            if (defer)
            {
                _loadAt = Time.unscaledTime + PreviewDelayMs / 1000f;
                return;
            }
            _start = _stageTime;
            if (Current == null)
                return;
            try
            {
                var (path, skin) = _book.ModelPath(Current);
                _model = _book.Models.OpenModel(path, skin);
                _waitingForCatalog = _model == null && _book.Models.CatalogUnavailable;
                // Capture the icon before the stage changes the camera or animates the model.
                if (_model != null && ThumbnailsVisible)
                    _book.Models.Get(path, skin, _model);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Unable to inspect {Current.Name}: {error.Message}");
            }
            if (_model == null)
            {
                _figure.style.scale = StyleKeyword.Null;
                _figure.style.opacity = 1;
                ItemPlaceholder(_figure);
                return;
            }
            _loaded = Current;
            _modelBounds = _model.InitialBounds;
            ResetView();
        }

        private void ReleaseModel()
        {
            _waitingForCatalog = false;
            _loadAt = null;
            if (_figure != null)
                _figure.image = null;
            ReleaseTrace(_outline);
            _model?.Dispose();
            _model = null;
            _loaded = null;
            ReleaseSilhouette();
        }

        private void ReleaseSilhouette()
        {
            if (_silhouette == null)
                return;
            _silhouette.Release();
            Destroy(_silhouette);
            _silhouette = null;
        }

        private void ResetView()
        {
            _zoom = 1;
            _spin = 0;
            _yaw = Monster ? 164 : _model?.Orbit.x ?? 160;
            _pitch = Monster ? 6 : _model?.Orbit.y ?? 12;
            _nextFrame = 0;
        }

        private void StartReveal()
        {
            ResetView();
            StopFlight();
            _revealAt = _stageTime;
            ShowBanner();
            SetPanelsEnabled(false);
            Navigation();
        }

        private void ShowBanner()
        {
            _bannerTitle.text = Current.Pending ? T("初  次  收  录", "初  次  收  錄") : T("藏  品  重  现", "藏  品  重  現");
            _bannerName.text = Current.Name;
            _banner.visible = true;
            _glass.userData = ActionId.Skip;
        }

        private void FinishReveal()
        {
            ResetInput();
            _revealAt = -1;
            _backlight.MarkDirtyRepaint();
            _forelight.MarkDirtyRepaint();
            _arrivalAt = _stageTime;
            UiSound.Play(UiEffect.Seal);
            _banner.visible = false;
            _glass.userData = ActionId.Stage;
            if (Current.Pending)
            {
                _book.MarkPresented(_hall);
                Current.Pending = false;
                MarkViewed();
                var tile = _tiles[_index % PerPage];
                _incoming = tile.Q<Image>("miniature");
                _incoming.tintColor = new Color32(14, 17, 22, 185);
                UpdateRaceCount();
            }
            Inspect(_full);
            _nextFrame = 0;
        }

        private void LightTile()
        {
            if (_incoming == null)
                return;
            _incoming.tintColor = Color.white;
            _incoming = null;
            UpdateRaceCount();
        }

        private void StopFlight()
        {
            if (_arrivalAt < 0)
                return;
            if (_stageTime - _arrivalAt < FlightTime + SealTime)
                UiSound.StopEffects();
            _arrivalAt = -1;
            ReleaseTrace(_outline);
            LightTile();
            _flight.MarkDirtyRepaint();
        }

        private void SetPanelsEnabled(bool enabled)
        {
            // The batch overlay already intercepts input. Keep the landing tiles at full brightness.
            _grid.SetEnabled(enabled || Batch);
            _info.SetEnabled(enabled || Batch);
            _inspect.visible = enabled && Current?.Collected == true;
            if (enabled)
                _glass.PlaceBehind(_inspect);
            else
                _glass.BringToFront();
        }

        private void Inspect(bool full)
        {
            if (full)
            {
                StopFlight();
                if (_model == null)
                    LoadModel();
                MarkViewed();
            }
            if (_full != full)
                ResetNavigation();
            _full = full;
            SetPanelsEnabled(!full);
            if (!full)
                _zoom = Mathf.Min(_zoom, 1.12f);
            Navigation();
        }

        protected override void OnPress(VisualElement target)
        {
            if (target == _glass)
            {
                _spin = 0;
                _lastDragAt = Time.unscaledTime;
            }
        }

        protected override bool CanDrag(VisualElement target) =>
            target == _glass && !Presenting && Current?.Collected == true;

        protected override void OnDrag(VisualElement target, Vector2 origin, Vector2 position)
        {
            Vector2 delta = position - PreviousDragPosition;
            if (_pinch <= 0)
            {
                // Estimate release speed in seconds, independent of the display refresh rate.
                float elapsed = Time.unscaledTime - _lastDragAt;
                _lastDragAt = Time.unscaledTime;
                if (elapsed > 0)
                    _spin = Mathf.Clamp(delta.x * .5f / (U * elapsed), -230, 230);
                RotateModel(delta * (.39f / U));
            }
        }

        protected override void EndDrag(Vector2? drop)
        {
            _pinch = 0;
            if (!drop.HasValue || Time.unscaledTime - _lastDragAt > .1f)
                _spin = 0;
        }

        private void RotateModel(Vector2 delta)
        {
            if (_loadAt.HasValue)
                LoadModel();
            _yaw += delta.x;
            _pitch = Mathf.Clamp(_pitch + delta.y, -66, 79);
        }

        private void Zoom(float delta)
        {
            if (_loadAt.HasValue && Current?.Collected == true)
                LoadModel();
            if (_model != null && Current.Collected)
                _zoom = Mathf.Clamp(_zoom + delta, .65f, _full ? 2.5f : 1.14f);
        }

        private void ViewInput(float dt)
        {
            var keys = Keyboard.current;
            var pad = Gamepad.current;
            if (!_full && Current?.Collected == true &&
                (keys?.spaceKey.wasPressedThisFrame == true || pad?.buttonWest.wasPressedThisFrame == true))
            {
                ChangeDevice(keys?.spaceKey.wasPressedThisFrame == true ? keys : pad);
                ShowDetails(true);
                return;
            }

            if (Current?.Collected != true || _model == null && !_loadAt.HasValue)
                return;
            Vector2 stick = pad?.rightStick.ReadValue() ?? Vector2.zero;
            float zoom = (pad?.rightTrigger.ReadValue() ?? 0) - (pad?.leftTrigger.ReadValue() ?? 0);
            if (stick.sqrMagnitude > .01f || Mathf.Abs(zoom) > .04f)
                ChangeDevice(pad);
            else if (keys != null)
            {
                stick.x = keys.dKey.ReadValue() - keys.aKey.ReadValue();
                stick.y = keys.wKey.ReadValue() - keys.sKey.ReadValue();
                zoom = keys.equalsKey.ReadValue() - keys.minusKey.ReadValue();
                if (stick != Vector2.zero || zoom != 0)
                    ChangeDevice(keys);
            }
            if (stick.sqrMagnitude > .01f)
                RotateModel(new Vector2(stick.x, -stick.y) * (132 * dt));
            if (Mathf.Abs(zoom) > .04f)
                Zoom(zoom * dt);
            if (Pressed(_glass) && TryPinch(_glass.worldBound, out var first, out var second))
            {
                _spin = 0;
                float distance = Vector2.Distance(first, second);
                if (_pinch > 0)
                    Zoom((distance - _pinch) / _diameter);
                _pinch = distance;
            }
            else
                _pinch = 0;
            if (!PointerPressed && _spin != 0)
            {
                float decay = Mathf.Exp(-6 * dt);
                _yaw += _spin * ((1 - decay) / 6);
                _spin *= decay;
                if (Mathf.Abs(_spin) < .25f)
                    _spin = 0;
            }
        }

        private static void RevealAudio(float previous, float time)
        {
            if (previous == 0 && time > 0)
                UiSound.Play(UiEffect.Gather);
            if (previous < 1.45f && time >= 1.45f)
                UiSound.Play(UiEffect.Reveal);
        }

        protected override void OnFrame()
        {
            base.OnFrame();
            if (Lobby || Combos || !Interactive || _details)
                return;
            // Opening the gallery can load a full page of models in one frame.
            // Keep that stall out of the reveal, including its particle trails.
            float dt = Mathf.Min(.06f, Time.unscaledDeltaTime);
            if (Revealing)
                RevealAudio(_stageTime - _revealAt, _stageTime + dt - _revealAt);
            _stageTime += dt;
            float now = _stageTime;
            if (Batch)
            {
                TickBatch(dt);
                return;
            }
            // Fullscreen pauses grid thumbnails. Share their retry schedule with the stage.
            if (Time.unscaledTime >= _loadAt || _waitingForCatalog && _book.Models.CanRetryCatalog)
                LoadModel();
            if (!Revealing && now >= _viewAt && Current?.Fresh == true)
                MarkViewed();
            if (Revealing && now - _revealAt > 2.85f)
                FinishReveal();
            if (!Revealing && Ready)
                ViewInput(dt);
            _enlarge = Mathf.MoveTowards(_enlarge, _full ? 1 : 0, dt * 2.1f);
            float full = Mathf.SmoothStep(0, 1, _enlarge);
            float v = Revealing ? now - _revealAt : -1;
            float sweep = Ease(Revealing ? v / 1.68f : (now - _start) / .42f);
            float pulse = Mathf.Exp(-Mathf.Pow((v - 1.06f) * 6, 2));
            float reveal = Revealing ? Mathf.SmoothStep(0, 1, v * 4) : _arrivalAt >= 0 ? 1 - Ease((now - _arrivalAt) / .45f) : 0;
            float hide = Mathf.Max(full, reveal);
            float width = _bounds.width;
            float height = _bounds.height;
            float revealScale = Mathf.Min(width * 1.04f, height * 1.13f) / _diameter;
            // Settle the camera before the outline lifts off. Only the panels move during flight.
            float framing = Revealing ? reveal * Mathf.SmoothStep(0, 1, (2.85f - v) / .42f) : 0;
            float scale = Mathf.Lerp(1, revealScale, Mathf.Max(full, framing));
            float centerY = Mathf.Lerp(_centerY, height * Mathf.Lerp(.46f, RevealCenter, framing), Mathf.Max(full, framing));
            _stage.style.scale = new Scale(new Vector2(scale, scale));
            _stage.style.translate = new Translate(0, centerY - _centerY);
            _grid.style.opacity = _info.style.opacity = 1 - hide;
            _grid.style.translate = new Translate(-86 * _u * hide, 0);
            _info.style.translate = new Translate(86 * _u * hide, 0);
            _header.style.opacity = _footer.style.opacity = (1 - 3.8f * full * (1 - full)) * (Revealing ? 1 : 1 - reveal);
            _inspect.style.opacity = 1 - hide;
            if (_full || Revealing)
                Place(_glass, 0, 0, width, height - 86 * U);
            else
                Place(_glass, _portrait ? 0 : _column, 78 * U, _portrait ? width : width - 2 * _column,
                    _portrait ? _centerY * 2 - 130 * U : height - 174 * U);
            RotateStage(sweep);
            _aura.style.opacity = .57f + .11f * Mathf.Sin(now * 1.2f) + pulse * .32f;
            if (Revealing)
            {
                _banner.style.opacity = Mathf.SmoothStep(0, 1, (v - .88f) / .46f) * Mathf.SmoothStep(0, 1, (2.77f - v) / .35f);
                _banner.style.translate = new Translate(0, 25 * U * (1 - Ease((v - .62f) / .8f)));
                _backlight.MarkDirtyRepaint();
                _forelight.MarkDirtyRepaint();
            }
            if (_arrivalAt >= 0)
            {
                float elapsed = now - _arrivalAt;
                if (elapsed >= FlightTime && _incoming != null)
                {
                    LightTile();
                    _refreshPrompts = true;
                }
                if (elapsed > FlightTime + SealTime)
                    StopFlight();
                else
                    _flight.MarkDirtyRepaint();
            }
            if (_model == null)
                return;
            // Beyond the camera limit only the displayed image grows.
            _figure.style.scale = new Scale(Vector2.one * Mathf.Max(1, _zoom / MaxCameraZoom));
            if (now >= _nextFrame || Revealing || (_full || Pressed(_glass)) && _renderedPose != (_yaw, _pitch, CameraZoom))
                RenderModel(now, v, sweep, pulse);
            if (Monster)
                _figure.style.translate = new Translate(0, _floorOffset * (1 - full));
            if (_arrivalAt >= 0)
                FlyOutline(now - _arrivalAt);
        }

        private void RotateStage(float sweep)
        {
            _halo.style.rotate = new Rotate(new Angle(_stageTime * 1.2f - 30 * (1 - sweep)));
            _pool.style.rotate = new Rotate(new Angle(-_stageTime * 3 + 60 * (1 - sweep)));
        }

        private void RenderModel(float now, float v, float sweep, float pulse)
        {
            _nextFrame = NextPreviewFrame(now, _nextFrame, 1f / 60);
            if (!ResizePending || _renderSide == 0)
                _renderSide = Mathf.Clamp(Mathf.RoundToInt(_diameter * (Monster ? 1.2f : .85f)), 384, 1536);
            int side = _renderSide;
            // Static exhibits can keep their image once the entrance camera settles.
            var pose = (_yaw, _pitch, CameraZoom);
            if (_model.Duration <= 0 && !Revealing && sweep == 1 && _renderedPose == pose &&
                _figure.image is RenderTexture image && image != null && image.width == side && image.IsCreated())
                return;
            if (_model.Duration > 0)
                _model.Sample(Mathf.Repeat(now - _start, _model.Duration));
            var extents = _modelBounds.extents;
            float radius = Mathf.Max(.01f, Mathf.Max(extents.y, Mathf.Max(extents.x, extents.z)));
            float distance = radius * 5 + 1;
            float size = radius * 1.5f / (CameraZoom * Mathf.Lerp(Revealing ? .8f : .91f, 1, sweep));
            // Anchor the standing pose to the pool. Fade back to orbiting the centre for steep angles and close-ups.
            if (Monster)
            {
                float upright = 1 - Mathf.InverseLerp(6, 60, Mathf.Abs(_pitch));
                _floorOffset = _diameter * (.33f - extents.y / (2 * size)) * upright;
            }
            float yaw = _yaw - (1 - sweep) * (Revealing ? 169 : 30);
            Vector3 position = _modelBounds.center - Quaternion.Euler(_pitch, yaw, 0) * Vector3.forward * distance;
            _model.SetFixedOrthographicCamera(position, _modelBounds.center, Vector3.up, size, 1, .01f, distance * 2);
            var result = _model.RenderIsolated(side, side, Color.clear);
            if (result == null)
                return;
            _renderedPose = !Revealing && sweep == 1 ? pose : default;
            _figure.style.opacity = Revealing || _arrivalAt >= 0 ? 1 : Mathf.Clamp01((now - _start) * 8);
            if (Current.Collected && (!Revealing || v > 1.45f))
            {
                _figure.image = result;
                ReleaseSilhouette();
                return;
            }
            _revealMaterial ??= new Material(Load<Shader>("UI/Party/CatalogueReveal"));
            if (_silhouette != null && _silhouette.width != side)
                ReleaseSilhouette();
            if (_silhouette == null)
                _silhouette = new RenderTexture(side, side, 0);
            _revealMaterial.SetFloat("_Sweep", -.04f + 1.08f * Mathf.SmoothStep(0, 1, (v - .11f) / 1.06f));
            _revealMaterial.SetFloat("_Pulse", pulse);
            BlitReveal(result, _silhouette, 0);
            _figure.image = _silhouette;
        }
    }
}
