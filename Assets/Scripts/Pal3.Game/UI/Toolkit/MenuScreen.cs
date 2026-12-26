// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using System;
    using Input;
    using Settings;
    using UnityEngine;
    using UnityEngine.UIElements;

    // A page owns its document and input for exactly as long as it is on screen.
    internal abstract partial class MenuScreen : MonoBehaviour
    {
        private PanelSettings _panel;
        private Func<bool> _canUse;
        private bool _closed;
        private bool _focused = true;
        private bool _paused;

        protected VisualElement Root
        {
            get; private set;
        }

        protected bool Interactive => !_closed && _focused && !_paused && isActiveAndEnabled &&
            _canUse != null && _canUse() && _actions.enabled;

        protected static T Load<T>(string path) where T : UnityEngine.Object =>
            Resources.Load<T>(path) ?? throw new InvalidOperationException($"Missing menu resource {path}.");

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
            _panel = ScriptableObject.CreateInstance<PanelSettings>();
            _panel.themeStyleSheet = Load<ThemeStyleSheet>("UI/Toolkit/MenuTheme");
            _panel.scaleMode = PanelScaleMode.ConstantPixelSize;
            _panel.sortingOrder = 1;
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
            if (Root.Q("glints") is { } glints)
            {
                glints.generateVisualContent += MenuArt.DrawGlints;
                glints.schedule.Execute(glints.MarkDirtyRepaint).Every(33);
            }
            Root.style.unityFontDefinition = FontDefinition.FromFont(Load<Font>("Fonts/LXGWWenKai-Regular"));
        }

        protected static void Place(VisualElement element, float x, float y, float w, float h)
        {
            element.style.left = x;
            element.style.top = y;
            element.style.width = w;
            element.style.height = h;
        }

        protected static Rect SafeArea(Rect safe, int width, int height) =>
            safe.width > 0 && safe.height > 0
                ? new Rect(safe.x, height - safe.yMax, safe.width, safe.height)
                : new Rect(0, 0, width, height);

        protected void LateUpdate()
        {
            ReadInput();
            if (!_closed)
                OnFrame();
        }

        protected virtual void OnFrame()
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

        protected void OnApplicationFocus(bool focused)
        {
            _focused = focused;
            ResetInput();
        }

        protected void OnApplicationPause(bool paused)
        {
            _paused = paused;
            ResetInput();
        }
    }
}
