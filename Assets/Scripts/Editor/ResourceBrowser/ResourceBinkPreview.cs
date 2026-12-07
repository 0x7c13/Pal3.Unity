// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.ResourceBrowser
{
    using System;
    using System.IO;
    using Game.Video;
    using UnityEditor;
    using UnityEditor.SceneManagement;
    using UnityEngine;
    using UnityEngine.SceneManagement;

    // Uses the runtime streaming decoder in an owned preview scene, including its audio clock.
    public sealed class ResourceBinkPreview : IDisposable
    {
        private readonly Func<Stream> _openStream;
        private readonly float _volume;
        private Scene _scene;
        private GameObject _root;
        private RenderTexture _texture;
        private double _lastUpdate;
        private double _time;
        private double _duration;
        private int _width, _height;
        private bool _initialized, _finished, _loop, _disposed;

        public BinkVideoPlayer Player
        {
            get; private set;
        }

        public string Error
        {
            get; private set;
        }

        public bool Ready => Player != null && _texture != null && Error == null;

        public bool IsPlaying => Ready && Player.IsPlaying && !Player.IsPaused;

        public RenderTexture Texture => _texture;

        public ResourceBinkPreview(Func<Stream> openStream, float volume = 1)
        {
            _openStream = openStream ?? throw new ArgumentNullException(nameof(openStream));
            _volume = Application.isBatchMode ? 0 : volume;
        }

        public void Tick()
        {
            if (_disposed || Error != null)
                return;
            double now = EditorApplication.timeSinceStartup;
            if (!_initialized)
            {
                _initialized = true;
                _scene = EditorSceneManager.NewPreviewScene();
                _root = new GameObject("Resource Bink preview") { hideFlags = HideFlags.HideAndDontSave };
                SceneManager.MoveGameObjectToScene(_root, _scene);
                Player = _root.AddComponent<BinkVideoPlayer>();
                Player.ManualUpdate = true;
                Player.runInEditMode = true;
                _texture = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGB32)
                {
                    name = "Resource Bink video",
                    hideFlags = HideFlags.HideAndDontSave
                };
                Start(false);
            }
            else if (IsPlaying)
            {
                Player.Advance(Math.Max(0, now - _lastUpdate));
                if (!_finished)
                    _time = Player.TimeSeconds;
            }
            _lastUpdate = now;
            if (_finished && _loop)
                Start(true);
            if (IsPlaying)
                EditorApplication.QueuePlayerLoopUpdate();
        }

        public void SetPlaying(bool playing)
        {
            if (!Ready || _disposed)
                return;
            if (_finished && playing)
                Start(true);
            else
                Player.SetPaused(!playing);
            _lastUpdate = EditorApplication.timeSinceStartup;
        }

        public void Restart()
        {
            if (Ready && !_disposed)
                Start(IsPlaying);
        }

        private void Start(bool playing)
        {
            _finished = false;
            _time = 0;
            Stream input = null;
            try
            {
                Player.Stop();
                input = _openStream();
                Player.Play(input, _texture, _volume,
                    onCompleted: () =>
                    {
                        _finished = true;
                        _time = _duration;
                    },
                    onError: error => Error = error.Message,
                    playOnStart: playing,
                    onVideoSize: (width, height) =>
                    {
                        _width = width;
                        _height = height;
                        if (_texture.IsCreated())
                            _texture.Release();
                        _texture.width = width;
                        _texture.height = height;
                        _texture.Create();
                    },
                    audioEnabled: _volume > 0);
                input = null;
                _duration = Player.DurationSeconds;
            }
            catch (Exception error)
            {
                input?.Dispose();
                Player.Stop();
                Error = error.Message;
            }
            _lastUpdate = EditorApplication.timeSinceStartup;
        }

        public void Draw()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button(IsPlaying ? "Pause" : "Play", EditorStyles.toolbarButton, GUILayout.Width(60)))
                    SetPlaying(!IsPlaying);
                if (GUILayout.Button("Replay", EditorStyles.toolbarButton, GUILayout.Width(60)))
                {
                    Restart();
                    SetPlaying(true);
                }
                _loop = GUILayout.Toggle(_loop, "Loop", EditorStyles.toolbarButton, GUILayout.Width(50));
            }
            GUILayout.Label($"{_width} × {_height} · {_time:F2} / {_duration:F2} s", EditorStyles.miniLabel);
            Rect rect = GUILayoutUtility.GetRect(100, 10000, 100, 10000, GUILayout.ExpandHeight(true));
            EditorGUI.DrawRect(rect, Color.black);
            GUI.DrawTexture(rect, _texture, ScaleMode.ScaleToFit);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_root != null)
                UnityEngine.Object.DestroyImmediate(_root);
            if (_texture != null)
            {
                _texture.Release();
                UnityEngine.Object.DestroyImmediate(_texture);
            }
            if (_scene.IsValid())
                EditorSceneManager.ClosePreviewScene(_scene);
            Player = null;
            _root = null;
            _texture = null;
        }
    }
}
