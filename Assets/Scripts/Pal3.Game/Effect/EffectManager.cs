// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect
{
    using System;
#if PAL3A
    using System.Collections;
    using Core.Contract.Enums;
    using Core.DataReader.Data;
    using Engine.Core.Implementation;
    using Engine.Logging;
    using Engine.Services;
    using Runtime;
    using UnityEngine;
#endif
    using Actor;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.DataReader.Dat;
    using Core.Primitives;
    using Core.Utilities;
    using Data;
    using Engine.Extensions;
    using Scene;

    using Vector3 = UnityEngine.Vector3;

    public sealed class EffectManager : IDisposable,
        ICommandExecutor<EffectPreLoadCommand>,
        ICommandExecutor<EffectAttachToActorCommand>,
        ICommandExecutor<EffectSetPositionCommand>,
        ICommandExecutor<EffectPlayCommand>,
#if PAL3A
        ICommandExecutor<NanGongHuangEnableTransformEffectCommand>,
        ICommandExecutor<NanGongHuangDisableTransformEffectCommand>,
        ICommandExecutor<ScenePostLoadingNotification>,
#endif
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private readonly EffectRuntime _effects;
        private readonly SceneManager _sceneManager;
#if PAL3A
        private EffectAttachToActorCommand _attachedActor;
        private readonly GameResourceProvider _resources;
        private SparNode _transformAura;
        private bool _transformAuraEnabled;
#endif
        private Vector3 _originalPosition;

        private const string EFFECT_LINKER_FILE_NAME = "efflinker.dat";
        private EffectLinkerFile _effectLinkerFile;

        public EffectManager(GameResourceProvider resourceProvider,
            SceneManager sceneManager)
        {
            _effects = Requires.IsNotNull(resourceProvider, nameof(resourceProvider)).Effects;
#if PAL3A
            _resources = resourceProvider;
#endif
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));

            _effectLinkerFile = resourceProvider.GetGameResourceFile<EffectLinkerFile>(
                FileConstants.CombatDataFolderVirtualPath + EFFECT_LINKER_FILE_NAME);

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            ClearSceneEffects();
        }

        public void Execute(EffectPreLoadCommand command)
        {
            // Playback also loads on demand if asynchronous preloading has not completed.
            Pal3.Instance.StartCoroutine(_effects.PreloadAsync(command.EffectGroupId));
        }

        public void Execute(EffectPlayCommand command)
        {
            if (_sceneManager.GetCurrentScene() is not { } currentScene)
                return;
            float scale = 1f;
#if PAL3A
            if (_attachedActor is { } attach &&
                !currentScene.GetActorGameEntity(attach.ActorId).IsNullOrDisposed())
            {
                HandleNanGongHuangTransformEffect(attach, command, currentScene);
                scale = currentScene.Patch.ActorEffectScale(command.EffectGroupId, attach.ActorId) ?? scale;
            }
#endif
            // Both games retain the last position when cmd_CEft_Role cannot find
            // its actor. Playback uses that snapshot even if the actor is gone.
            _effects.Play(command.EffectGroupId,
                _sceneManager.GetSceneRootGameEntity(), _originalPosition, scale);
        }

#if PAL3A
        public void Execute(NanGongHuangEnableTransformEffectCommand command)
        {
            _transformAuraEnabled = true;
            StartTransformAura();
        }

        public void Execute(NanGongHuangDisableTransformEffectCommand command)
        {
            _transformAuraEnabled = false;
            StopTransformAura();
        }

        public void Execute(ScenePostLoadingNotification notification)
        {
            if (_transformAuraEnabled)
                StartTransformAura();
        }

        private void StartTransformAura()
        {
            const string path = "effect\\spar\\abc.par";
            GameScene scene = _sceneManager.GetCurrentScene();
            int id = (int)PlayerActorId.NanGongHuang;
            if (_transformAura != null || scene?.GetActorGameEntity(id) is not { } actor ||
                !_resources.FileExists(EffectResources.Normalize(path)))
                return;

            var root = new GameObject("Nangong Huang transformation aura") { hideFlags = HideFlags.DontSave };
            try
            {
                var definition = new EffectDefinition { ParticleFileName = path, InitSize = 1, InitColor = uint.MaxValue };
                _transformAura = new SparNode(root, definition, Array.Empty<EffectTask>(), Vector3.zero, 0,
                    _resources.EffectResources, 1, standalone: true);
                _effects.TrackSceneEffect(new GameEntity(root));
                Pal3.Instance.StartCoroutine(UpdateTransformAura(scene, actor, id, root, _transformAura));
            }
            catch (Exception exception)
            {
                UnityEngine.Object.Destroy(root);
                EngineLogger.LogWarning($"Unable to start the transformation aura: {exception.Message}");
            }
        }

        private IEnumerator UpdateTransformAura(GameScene scene, Engine.Core.Abstraction.IGameEntity actor,
            int actorId, GameObject root, SparNode aura)
        {
            float time = 0f;
            var action = actor.GetComponent<VertexAnimationActorActionController>();
            UnityEngine.Camera camera = UnityEngine.Camera.main;
            while (ReferenceEquals(_transformAura, aura) && !actor.IsNullOrDisposed())
            {
                if (GameTimeProvider.Instance.IsPaused)
                {
                    yield return null;
                    continue;
                }

                GameActor model = scene.GetActor(actorId);
                bool visible = model.IsActive && !_sceneManager.IsDisposing &&
                    !_sceneManager.IsOverworldSuspendedForBattle;
                if (root.activeSelf != visible)
                    root.SetActive(visible);
                if (visible)
                {
                    float delta = GameTimeProvider.Instance.DeltaTime;
                    time += delta;
                    float height = string.Equals(model.Name, ActorConstants.NanGongHuangWolfModeActorName,
                        StringComparison.OrdinalIgnoreCase) ? 80f : 62f;
                    root.transform.position = scene.Patch.TransformAuraPosition(action) ??
                        actor.Transform.Position + Vector3.up * height.ToUnityDistance();
                    aura.Step(time, delta);
                    aura.Render(camera);
                }

                yield return null;
            }
        }

        private void StopTransformAura()
        {
            _transformAura?.Dispose();
            _transformAura = null;
        }

        internal void SelectNanGongHuangForm(bool wolf)
        {
            const int actorId = (int)PlayerActorId.NanGongHuang;
            if (_sceneManager.GetCurrentScene() is not { } scene ||
                scene.GetActorGameEntity(actorId).IsNullOrDisposed())
                return;

            string model = wolf ? ActorConstants.NanGongHuangWolfModeActorName : ActorConstants.NanGongHuangHumanModeActorName;
            if (scene.GetActor(actorId).Name != model)
                ChangeActorModel(scene, actorId, model);
        }

        private static void HandleNanGongHuangTransformEffect(EffectAttachToActorCommand attachment,
            EffectPlayCommand effect, GameScene scene)
        {
            // Other scenes also change form with the effect alone.
            if (effect.EffectGroupId == 164)
                ChangeActorModel(scene, attachment.ActorId, ActorConstants.NanGongHuangWolfModeActorName);
            else if (effect.EffectGroupId == 315)
                ChangeActorModel(scene, attachment.ActorId, ActorConstants.NanGongHuangHumanModeActorName);
        }

        private static void ChangeActorModel(GameScene scene, int actorId, string model)
        {
            GameActor actor = scene.GetActor(actorId);
            actor.ChangeName(model);
            if (actor.IsActive)
            {
                scene.GetActorGameEntity(actorId).GetComponent<ActorActionController>()
                    .PerformAction(actor.GetIdleAction(), overwrite: true);
            }
        }
#endif

        public void Execute(EffectSetPositionCommand command)
        {
#if PAL3A
            _attachedActor = null;
#endif
            _originalPosition = new GameBoxVector3(command.GameBoxXPosition, command.GameBoxYPosition, command.GameBoxZPosition).ToUnityPosition();
        }

        public void Execute(EffectAttachToActorCommand command)
        {
#if PAL3A
            _attachedActor = command;
#endif
            var scene = _sceneManager.GetCurrentScene();
            var actor = scene?.GetActorGameEntity(command.ActorId);
            if (!actor.IsNullOrDisposed())
            {
                var root = (UnityEngine.Transform)_sceneManager.GetSceneRootGameEntity().Transform.NativeObject;
                var transform = (UnityEngine.Transform)actor.Transform.NativeObject;
                // cmd_CEft_Role captures the position immediately and adds two
                // GameBox units. It does not attach the effect to a moving actor.
                _originalPosition = root.InverseTransformPoint(transform.position) + Vector3.up * 0.1f;
            }
        }

        public void Execute(SceneLeavingCurrentSceneNotification command) => ClearSceneEffects();

        public void Execute(ResetGameStateCommand command)
        {
#if PAL3A
            _transformAuraEnabled = false;
#endif
            ClearSceneEffects();
        }

        private void ClearSceneEffects()
        {
#if PAL3A
            _attachedActor = null;
            StopTransformAura();
#endif
            _originalPosition = Vector3.zero;
            _effects.ClearPlayedEffects();
        }
    }
}
