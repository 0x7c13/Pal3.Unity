// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using System;
    using System.Collections.Generic;
    using Input;
    using Settings;
    using UnityEngine;
    using UnityEngine.UIElements;

    // A page owns its document and input for exactly as long as it is on screen.
    internal abstract partial class MenuScreen : MonoBehaviour
    {
        protected const int PreviewDelayMs = 200;
        protected const int BackdropDownsample = 6;

        private float _backdropRefreshAt;
        private PanelSettings _panel;
        private Func<bool> _canUse;
        private bool _closed;
        private bool _focused = true;
        private bool _paused;

        protected VisualElement Root
        {
            get; private set;
        }

        protected MenuLight Feedback
        {
            get; private set;
        }

        protected bool ResizePending => _backdropRefreshAt > 0;

        internal bool InputSuspended => !_focused || _paused;

        protected bool Interactive => !_closed && !InputSuspended && isActiveAndEnabled &&
            _canUse != null && _canUse() && _actions.enabled;

        // Holding these references keeps Unity's Resources cache warm through scene unloads.
        // Leave large settings illustrations and save previews to their owning pages.
        internal static UnityEngine.Object[] Preload(bool rose, IEnumerable<string> tabs)
        {
            var assets = new List<UnityEngine.Object>
            {
                Load<PanelSettings>("UI/Toolkit/GamePanel"),
                Load<StyleSheet>("UI/Toolkit/Menu"),
                Load<Font>("Fonts/LXGWWenKai-Regular"),
                MenuArt.Shushan
            };
            foreach (string page in new[] { "Title", "Party", "Saves", "Options", "Library" })
            {
                assets.Add(Load<VisualTreeAsset>($"UI/{page}/{page}"));
                assets.Add(Load<StyleSheet>($"UI/{page}/{page}Style"));
            }
            foreach (string name in tabs)
                assets.Add(Load<Texture2D>("UI/Party/" + name));
            foreach (string name in new[] { "Corner", "Clock", "Coins", "Sort", "Inspect", "Seal", "Craft", "SpellArt", "SpellBackdrop", "FormationWheel", "FormationArt",
                "CatalogueIcons", "CatalogueHalo", "CataloguePool", "CatalogueGlow", "CatalogueElements" })
                assets.Add(Load<Texture2D>("UI/Party/" + name));
            string palette = rose ? "rose" : "blue";
            for (int i = 0; i < 4; i++)
                assets.Add(Load<Texture2D>("UI/Party/" + palette + i));
            foreach (string name in new[] { "common", "display", "spark", "pad", "box", "info", "check", "music", "sfx", "camera", "clock" })
                assets.Add(Load<Texture2D>("UI/Options/" + name));
            return assets.ToArray();
        }

        protected internal static T Load<T>(string path) where T : UnityEngine.Object =>
            Resources.Load<T>(path) ?? throw new InvalidOperationException($"Missing menu resource {path}.");

        // A serialized panel keeps the UI Toolkit shaders reachable in player builds.
        // Each document needs its own sorting order, scale and lifetime.
        internal static PanelSettings CreatePanel(float order)
        {
            var panel = Instantiate(Load<PanelSettings>("UI/Toolkit/GamePanel"));
            panel.sortingOrder = order;
            return panel;
        }

        protected static T Open<T>(Transform owner, string page, InputManager input, InputPromptStyle prompts,
            Func<bool> canUse, Action<T> initialize) where T : MenuScreen
        {
            var host = new GameObject(page);
            host.SetActive(false);
            host.transform.SetParent(owner, false);
            var screen = host.AddComponent<T>();
            try
            {
                screen._canUse = canUse;
                screen._input = input;
                screen._actions = input.GetPlayerInputActions().UI;
                screen._preference = prompts;
                screen.BuildDocument(page);
                initialize(screen);
                screen.ChangeDevice(input.GetLastActiveInputDevice());
                screen.BindInput();
                return screen;
            }
            catch
            {
                screen.Close();
                throw;
            }
        }

        private void BuildDocument(string page)
        {
            string path = $"UI/{page}/{page}";
            _panel = CreatePanel(1);
            var document = gameObject.AddComponent<UIDocument>();
            document.panelSettings = _panel;
            document.visualTreeAsset = Load<VisualTreeAsset>(path);
            gameObject.SetActive(true);
            var tree = document.rootVisualElement;
            tree.style.flexGrow = 1;
            tree.styleSheets.Add(Load<StyleSheet>("UI/Toolkit/Menu"));
            tree.styleSheets.Add(Load<StyleSheet>(path + "Style"));
            Root = tree.ElementAt(0);
            Root.AddToClassList("menu");
            Feedback = new MenuLight(Root);
            if (Root.Q("glints") is { } glints)
            {
                glints.generateVisualContent += MenuArt.DrawGlints;
                glints.schedule.Execute(glints.MarkDirtyRepaint).Every(33);
            }
            Root.style.unityFontDefinition = FontDefinition.FromFont(Load<Font>("Fonts/LXGWWenKai-Regular"));
        }

        protected internal static void Place(VisualElement element, float x, float y, float w, float h)
        {
            element.style.left = x;
            element.style.top = y;
            element.style.width = w;
            element.style.height = h;
        }

        // Layout snaps to the panel grid. Keep fractional motion in the transform instead.
        protected internal static void PlaceMoving(VisualElement element, float x, float y, float w, float h)
        {
            Place(element, 0, 0, w, h);
            element.style.translate = new Translate(x, y);
        }

        protected static void SetFill(VisualElement element, float fraction)
        {
            element.style.transformOrigin = new TransformOrigin(0, 0);
            element.style.scale = new Scale(new Vector3(Mathf.Clamp01(fraction), 1, 1));
        }

        protected static Rect SafeArea(Rect safe, int width, int height) =>
            safe.width > 0 && safe.height > 0
                ? new Rect(safe.x, height - safe.yMax, safe.width, safe.height)
                : new Rect(0, 0, width, height);

        protected void LateUpdate()
        {
            ReadInput();
            if (_closed)
                return;
            OnFrame();
            if (ResizePending && Time.unscaledTime >= _backdropRefreshAt && Interactive)
                RequestBackdropRefresh(immediate: true);
        }

        protected virtual void OnFrame()
        {
        }

        // Layout follows the window immediately. Only the expensive render waits for it to settle.
        protected void RequestBackdropRefresh(bool immediate)
        {
            _backdropRefreshAt = immediate ? 0 : Time.unscaledTime + PreviewDelayMs / 1000f;
            if (immediate)
                RefreshBackdrop();
        }

        protected virtual void RefreshBackdrop()
        {
        }

        // Leave native controls (e.g. sliders and text fields) in charge of their own presses.
        protected abstract bool AcceptsPointer(VisualElement target);

        protected abstract void OnCommand(MenuCommand command, VisualElement target);

        protected abstract void OnPrompts(MenuPrompts prompts);

        protected virtual void OnInputReset()
        {
        }

        internal void Close()
        {
            if (_closed)
                return;
            _closed = true;
            gameObject.SetActive(false);
            ReleasePanel();
            Destroy(gameObject);
        }

        protected void OnDestroy() => ReleasePanel();

        protected virtual void ReleaseResources()
        {
        }

        private void ReleasePanel()
        {
            if (_panel == null)
                return;
            ReleaseResources();
            Destroy(_panel);
            _panel = null;
        }

        protected virtual void OnResume()
        {
        }

        protected void OnApplicationFocus(bool focused)
        {
            _focused = focused;
            ResetInput();
            if (focused && !_paused)
                OnResume();
        }

        protected void OnApplicationPause(bool paused)
        {
            _paused = paused;
            ResetInput();
            if (!paused && _focused)
                OnResume();
        }
    }
}
