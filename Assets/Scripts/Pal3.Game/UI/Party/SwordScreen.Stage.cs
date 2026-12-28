// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.UI.Party
{
    using System;
    using global::Pal3.ResourceBrowser;
    using NativeMenus;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class SwordScreen
    {
        private NativeMenuItemThumbnails _models;
        private ResourceModelPreview _bladeModel;
        private Material _inscriptions;
        private static readonly int Flow = Shader.PropertyToID("_Flow");
        private ResourceModelPreview _crystalModel;
        private Bounds _bladeBounds;
        private Bounds _crystalBounds;
        private Image _blade;
        private Image _crystal;
        private Image _halo;
        private Image _glow;
        private Image _pool;
        private VisualElement _front;
        private VisualElement _rear;
        private float _diameter;
        private float _nextFrame;
        private float _start;
        private float _purifiedAt = -1;
        private bool _strikePlayed;
        private int _height;

        private bool Celebrating => _purifiedAt >= 0;

        private void Stage(float x, float y, float diameter)
        {
            _diameter = diameter;
            float r = diameter / 2;
            var stage = Box(_body, new Rect(x - r, y - r, diameter, diameter));
            stage.style.opacity = Offering ? .18f : 1;
            _glow = StageArt(stage, "Glow", r, r, diameter, Elements[2]);
            _halo = StageArt(stage, "Halo", r, r, .83f * diameter, Gold);
            _halo.style.opacity = .58f;
            _pool = StageArt(stage, "Pool", r, .945f * diameter, .84f * diameter, Accent);
            _pool.style.scale = new Scale(new Vector2(1, .19f));
            _pool.visible = !Offering;
            var bounds = new Rect(0, 0, diameter, diameter);
            _rear = Box(stage, bounds);
            _rear.generateVisualContent += DrawLight;
            var frame = _bladeModel != null ? new Rect(.35f * diameter, .05f * diameter, .30f * diameter, .90f * diameter) :
                new Rect(.2f * diameter, .2f * diameter, .6f * diameter, .6f * diameter);
            _blade = Add(stage, new Image(), frame);
            _front = Box(stage, bounds);
            _front.generateVisualContent += DrawLight;
            if (Celebrating)
            {
                float size = diameter * .085f;
                for (int i = 0; i < _spirits.Length; i++)
                {
                    _spirits[i] = Add(stage, new Image
                    {
                        image = Load<Texture2D>("UI/Party/SpellArt"),
                        uv = new Rect((i + 1) / 8f, .125f, .125f, .125f),
                        tintColor = Elements[i]
                    }, new Rect(r - size / 2, r - size / 2, size, size));
                    _spirits[i].style.opacity = 0;
                }
            }
            _crystal = null;
            _nextFrame = 0;
            if (_bladeModel == null)
                ItemPlaceholder(_blade);
        }

        private ResourceModelPreview LoadModel(string file, out Bounds bounds)
        {
            bounds = default;
            ResourceModelPreview model = null;
            try
            {
                model = _models.OpenModel(MagicSwordArt.Folder + file + ".pol", file == "Sword" ? MagicSwordArt.Skin : null);
                if (file == "Sword" && model != null && _sword.FacesKnown && _sword.PurifiedFaces != 0)
                {
                    MagicSwordArt.ApplyMarkings(model, _sword.PurifiedFaces);
                    // The preview owns the material. Keep the glow in the blade's UVs as it turns.
                    _inscriptions = model.Root.GetComponentInChildren<MeshRenderer>(true).sharedMaterial;
                    _inscriptions.shader = Load<Shader>("UI/Party/SwordInscriptions");
                }
                bounds = model?.ComputeRootBounds() ?? default;
                return model;
            }
            catch (Exception ex)
            {
                model?.Dispose();
                Debug.LogWarning($"Unable to display {file}: {ex.Message}");
                return null;
            }
        }

        private void EndCelebration()
        {
            UiSound.StopEffects();
            _purifiedAt = -1;
            foreach (var glyph in _spirits)
                glyph.RemoveFromHierarchy();
            Array.Clear(_spirits, 0, _spirits.Length);
            _result.RemoveFromHierarchy();
            _result = null;
            _rightPanel.style.visibility = Visibility.Visible;
            _leftPanel.style.opacity = 1;
            Enter(_rightPanel, 0);
            _front.MarkDirtyRepaint();
            _rear.MarkDirtyRepaint();
            Navigation();
            Notify(FaceName + T(" 已净化", " 已淨化"));
        }

        protected override void OnFrame()
        {
            base.OnFrame();
            if (!Interactive)
                return;
            float now = Time.unscaledTime;
            float age = now - _start;
            float time = now - _purifiedAt;
            if (Celebrating)
            {
                _front.MarkDirtyRepaint();
                _rear.MarkDirtyRepaint();
                if (!_strikePlayed && time >= Strike && time < Duration)
                {
                    _strikePlayed = true;
                    UiSound.Play(UiEffect.Purify);
                }
                RitualFrame(time);
                if (time >= Duration)
                    EndCelebration();
            }
            float pulse = Celebrating ? Mathf.Exp(-25 * (time - Strike) * (time - Strike)) : 0;
            float turn = Celebrating ? 360 * Mathf.SmoothStep(0, 1, time / Strike) : 0;
            float reveal = ExhibitLight.Ease(age / .64f);
            float haloTurn = turn * .30f * (1 - ExhibitLight.Ease((time - Strike) / 1.3f));
            _halo.style.rotate = new Rotate(new Angle(age * 3 + haloTurn - (1 - reveal) * 40));
            _halo.style.opacity = .58f + .42f * pulse;
            _pool.tintColor = Color.Lerp(Accent, Gold, pulse);
            _glow.tintColor = Color.Lerp(Elements[2], Elements[_face / 2], .35f + .65f * pulse);
            _glow.style.opacity = .72f + .28f * pulse;
            _halo.style.scale = new Scale(Vector2.one * (.94f + .06f * reveal + .13f * pulse));
            _blade.style.scale = new Scale(Vector2.one * (1 + .095f * pulse));
            _blade.style.translate = new Translate(0, _diameter * (.012f * Mathf.Sin(age * 1.8f) - .073f * (1 - reveal)));
            _blade.style.opacity = reveal;
            float interval = Celebrating || reveal < 1 ? 0 : Offering ? 1f / 15 : 1f / 30;
            if (interval > 0 && now < _nextFrame)
                return;

            if (!ResizePending || _height == 0)
                _height = Mathf.Clamp(Mathf.RoundToInt(_diameter * 1.36f), 384, 1152);
            float yaw = 16 + age * 16 + (1 - reveal) * 110;
            if (Celebrating)
            {
                // Turn the selected face towards the player as the seals converge.
                // The +Z side samples the left half of the skin (yang).
                float face = (_face % 2 == 0) ? 180 : 0;
                float align = Mathf.SmoothStep(0, 1, time / Strike) * (1 - Mathf.SmoothStep(0, 1, (time - 2) / (Duration - 2)));
                float atImpact = 16 + (age - time + Strike) * 16;
                yaw += turn + (Mathf.DeltaAngle(atImpact, face) + atImpact - yaw) * align;
            }
            if (_inscriptions != null)
            {
                float sync = Mathf.InverseLerp(1, 20, _sword.ChargeCoefficient);
                float wave = Mathf.Repeat(age * Mathf.Lerp(.32f, .83f, sync), 1.48f) - .19f;
                float strike = Celebrating ? (time - Strike) / .78f : -1;
                _inscriptions.SetVector(Flow, new Vector4(wave, sync, strike, 0));
            }
            if (_bladeModel != null)
                _blade.image = Render(_bladeModel, _bladeBounds, _height / 3, _height, yaw);
            if (!Celebrating && _crystal != null && _crystalModel != null)
                _crystal.image = Render(_crystalModel, _crystalBounds, 128, 128, age * 98);
            _nextFrame = NextPreviewFrame(now, _nextFrame, interval);
        }

        private static RenderTexture Render(ResourceModelPreview model, Bounds bounds, int w, int h, float yaw)
        {
            var radius = bounds.extents.y * (w == h ? 1.34f : 1.05f);
            var position = bounds.center + Quaternion.Euler(0, yaw, 0) * Vector3.forward * 30;
            model.SetFixedOrthographicCamera(position, bounds.center, Vector3.up, radius, (float)w / h, .01f, 60);
            return model.RenderIsolated(w, h, Color.clear);
        }

        protected override void ReleaseResources()
        {
            if (Celebrating)
                UiSound.StopEffects();
            _bladeModel?.Dispose();
            _crystalModel?.Dispose();
            base.ReleaseResources();
        }
    }
}
#endif
