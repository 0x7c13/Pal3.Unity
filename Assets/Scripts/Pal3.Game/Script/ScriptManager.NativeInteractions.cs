// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Script
{
    using System;
    using Command;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.DataReader.Sce;
    using Scene.SceneObjects;
    using Waiter;

    internal readonly struct NativeSceneScriptSource
    {
        internal readonly SceFile File;
        internal readonly string Path;

        internal NativeSceneScriptSource(SceFile file, string path)
        {
            File = file;
            Path = path;
        }
    }

    public sealed partial class ScriptManager
    {
        private NativeInteractionRegistry<SceneObject, PalScriptRunner> _nativeInteractions;
        private NativeFrameUpdate _nativeFrameUpdate;

        private sealed class NativeFrameUpdate
        {
            internal Func<bool> OwnsFrame;
        }

        // Native160 changes the frame without interrupting PalScriptMgr's
        // already-started pool snapshot. The next outer update remains paused.
        internal void ContinueCurrentUpdateForNativeFrame(Func<bool> ownsFrame)
        {
            if (_executingScript != null && _nativeFrameUpdate != null)
                _nativeFrameUpdate.OwnsFrame = ownsFrame ?? throw new ArgumentNullException(nameof(ownsFrame));
        }

        internal NativeInteractionRegistry<SceneObject, PalScriptRunner> NativeInteractions =>
            _nativeInteractions ??= new NativeInteractionRegistry<SceneObject, PalScriptRunner>(IsRunnerActive);

        internal bool TryAddRegisteredScript(uint scriptId, out PalScriptRunner runner)
        {
            if (!TryAddScript(scriptId, false, out runner))
                return false;
            NativeInteractions.Register(null, runner);
            return true;
        }

        internal WaitUntilScriptFinished StartRegisteredInteractionScript(uint scriptId)
        {
            if (TryAddRegisteredScript(scriptId, out PalScriptRunner runner))
                return new WaitUntilScriptFinished(runner);
            _executeCommand(new ScriptFailedToRunNotification(scriptId));
            return null;
        }

        internal NativeSceneScriptSource CaptureNativeFrameSceneSource() =>
            new NativeSceneScriptSource(_currentSceFile, _currentSceneScriptFile);

        internal void RestoreNativeFrameSceneSource(NativeSceneScriptSource source)
        {
            _currentSceFile = source.File;
            _currentSceneScriptFile = source.Path;
        }

        // SceneLoad changes the source for new scene RunScript calls, but
        // already-running decoders keep their original source byte stream.
        // In particular this must not install the modern scene-load zero wait.
        internal void LoadNativeFrameSceneSource(SceFile file, string scriptFile)
        {
            _currentSceFile = file ?? throw new ArgumentNullException(nameof(file));
            _currentSceneScriptFile = scriptFile;
        }

        public void Execute(SceneLeavingCurrentSceneNotification notification) =>
            _nativeInteractions?.OnSceneChanged();
    }
}
#endif
