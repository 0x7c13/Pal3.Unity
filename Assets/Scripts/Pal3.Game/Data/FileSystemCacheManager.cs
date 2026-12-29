// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Data
{
    using System;
    using System.Diagnostics;
    using System.Threading.Tasks;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.DataReader.Cpk;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Utilities;
    using Engine.Logging;

    /// <summary>
    /// Cache/dispose Cpk archive into memory based on scenarios.
    /// </summary>
    public sealed class FileSystemCacheManager : IDisposable,
        ICommandExecutor<ScenePreLoadingNotification>
    {
        private readonly ICpkFileSystem _fileSystem;
        private string _currentCityName;
        private string _currentSceneName;

        public FileSystemCacheManager(ICpkFileSystem fileSystem)
        {
            _fileSystem = Requires.IsNotNull(fileSystem, nameof(fileSystem));
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            _fileSystem.DisposeAllInMemoryArchives();
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private bool TryGetArchive(string city, string scene, out string archive) =>
            _fileSystem.FileExists($"{city}{CpkConstants.FileExtension}{CpkConstants.DirectorySeparatorChar}{scene}", out archive);

        // Cross-city transitions can read the next file while Unity dismantles
        // the previous scene. The normal notification still owns the handoff.
        internal void PreloadWhileLeaving(ScnSceneInfo next, Action leave)
        {
            if (_fileSystem is not CpkFileSystem || string.IsNullOrEmpty(_currentCityName) ||
                next.IsCity(_currentCityName) ||
                !TryGetArchive(next.CityName.ToLower(), next.SceneName.ToLower(), out string archive))
            {
                leave();
                return;
            }

            var read = Task.Run(() => _fileSystem.LoadArchiveIntoMemory(archive));
            try
            {
                leave();
            }
            catch
            {
                // Join before releasing an abandoned destination. Preserve the
                // original teardown exception if the archive read also failed.
                try
                {
                    read.Wait();
                }
                catch (AggregateException)
                {
                }
                _fileSystem.DisposeInMemoryArchive(archive);
                throw;
            }
            try
            {
                read.GetAwaiter().GetResult();
            }
            catch
            {
                // The old scene is gone and ScenePreLoadingNotification will not run.
                // Forget its identity too so a retry into that city reloads the archive.
                ReleaseCurrentArchive();
                throw;
            }
        }

        private void ReleaseCurrentArchive()
        {
            if (!string.IsNullOrEmpty(_currentCityName))
            {
                if (TryGetArchive(_currentCityName, _currentSceneName, out string archiveName))
                {
                    _fileSystem.DisposeInMemoryArchive(archiveName);
                }

                EngineLogger.Log($"Disposed in-memory archive: <{archiveName}>");
            }
            _currentCityName = null;
            _currentSceneName = null;
        }

        public void Execute(ScenePreLoadingNotification notification)
        {
            string newCityName = notification.NewSceneInfo.CityName.ToLower();
            string newSceneName = notification.NewSceneInfo.SceneName.ToLower();

            // No need to do anything if the scene city is the same
            if (newCityName.Equals(_currentCityName, StringComparison.OrdinalIgnoreCase)) return;

            ReleaseCurrentArchive();

            // Load new scene cpk into memory
            {
                Stopwatch timer = Stopwatch.StartNew();
                if (TryGetArchive(newCityName, newSceneName, out string archiveName))
                {
                    _fileSystem.LoadArchiveIntoMemory(archiveName);
                }

                EngineLogger.Log($"Loaded archive <{archiveName}> into memory in {timer.ElapsedMilliseconds} ms");
            }

            _currentCityName = newCityName;
            _currentSceneName = newSceneName;
        }
    }
}