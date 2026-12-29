// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using System;
    using UnityEngine;
    using UnityEngine.UIElements;

    // Non-interactive, pixel-based presentation layers. Gameplay owns their input.
    internal sealed class VisualOverlay : MonoBehaviour
    {
        private PanelSettings _panel;
        private Rect _safe;
        private Vector2Int _size;

        internal VisualElement Root
        {
            get; private set;
        }

        internal Action<Rect> Layout;

        internal static VisualOverlay Create(Transform owner, string name, int order)
        {
            var host = new GameObject(name);
            host.transform.SetParent(owner, false);
            var view = host.AddComponent<VisualOverlay>();
            var panel = view._panel = ScriptableObject.CreateInstance<PanelSettings>();
            panel.themeStyleSheet = MenuScreen.Load<ThemeStyleSheet>("UI/Toolkit/MenuTheme");
            panel.scaleMode = PanelScaleMode.ConstantPixelSize;
            panel.sortingOrder = order;
            var doc = host.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            var root = view.Root = doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1;
            root.styleSheets.Add(MenuScreen.Load<StyleSheet>("UI/Toolkit/Menu"));
            root.AddToClassList("menu");
            root.style.backgroundColor = Color.clear;
            root.style.unityFontDefinition = FontDefinition.FromFont(MenuScreen.Load<Font>("Fonts/LXGWWenKai-Regular"));
            return view;
        }

        internal void Resize()
        {
            _size = new Vector2Int(Screen.width, Screen.height);
            _safe = GameViewport.Bounds;
            Layout?.Invoke(new Rect(_safe.x, Screen.height - _safe.yMax, _safe.width, _safe.height));
        }

        private void LateUpdate()
        {
            if (Layout != null && (_safe != GameViewport.Bounds || _size.x != Screen.width || _size.y != Screen.height))
                Resize();
        }

        internal void Close()
        {
            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (_panel != null)
                Destroy(_panel);
        }
    }
}
