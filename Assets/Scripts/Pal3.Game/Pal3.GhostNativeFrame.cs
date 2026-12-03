// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Actor.Controllers;
    using Camera;
    using Effect;
    using Command;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.DataReader.Sce;
    using Core.DataReader.Scn;
    using Core.DataReader.Nav;
    using Engine.Extensions;
    using GamePlay;
    using MiniGames;
    using Scene;
    using Script;
    using State;
    using UnityEngine;

    public sealed partial class Pal3
    {
        private static readonly HashSet<Type> GhostFrameWorldCommands = new[]
        {
            typeof(ActorController), typeof(ActorMovementController), typeof(ActorActionController),
            typeof(VertexAnimationActorActionController), typeof(SkeletalAnimationActorActionController),
            typeof(FlyingActorController), typeof(CameraManager), typeof(EffectManager),
            typeof(PlayerGamePlayManager), typeof(GameScene),
        }.SelectMany(type => type.GetInterfaces())
            .Where(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ICommandExecutor<>))
            .Select(type => type.GetGenericArguments()[0])
            .Where(type => Attribute.IsDefined(type, typeof(SceCommandAttribute)))
            .Concat(new[] { typeof(TeamOpenCommand), typeof(TeamCloseCommand),
                typeof(TeamOpenOnSceneChangeCommand), typeof(TeamCloseOnSceneChangeCommand),
                typeof(ActorActivatePetCommand), typeof(SceneActivateLegacyPetActorsCommand),
                typeof(ScriptVarSetMazeSwitchStatusCommand), typeof(ScriptVarSetObjectUsageStatusCommand) })
            .ToHashSet();

        private MiniGameScreen _ghostNativeFrameScreen;
        private GhostHuntRound _ghostNativeFrameRound;
        private GameScene _ghostNativeFrameScene;
        private int _ghostNativeFrameRoleId = -1;
        private int _ghostNativeFrameLayer = -1;
        private bool _ghostNativeFrameStarted;
        private NativeSceneScriptSource _ghostNativeWorldScriptSource;
        private NativeSceneScriptSource _ghostNativeFrameScriptSource;
        private bool _applyingGhostScriptControl;
        private Func<NativeArchiveQueryScene> _ghostNativeQuerySampler;
        private NativeArchiveQueryScene _ghostNativeClosingQueryScene;

        private ScnObjectInfo[] PrepareGhostNativeScene(MiniGameScreen screen)
        {
            if (screen == null || !screen.IsOpen || !ReferenceEquals(_miniGameHost?.Current, screen) ||
                _sceneManager.GetCurrentScene() is not { } world ||
                _gameStateManager.GetCurrentState() != GameState.UI)
                throw new InvalidOperationException("Native Ghost scene preparation requires the admitted screen and world.");
            int current = _playerActorManager.GetPlayerActorId();
            if (!NativeMainActorPoseState.IsMainRole(current) || world.GetActorGameEntity(current).IsNullOrDisposed())
                throw new NotSupportedException("Native Ghost scene preparation requires an actual main-role binding.");
            // Validate the next scene's data while the outgoing owner is intact.
            _gameResourceProvider.GetGameResourceFile<SceFile>(FileConstants.GetSceneSceFileVirtualPath("y01"));
            ScnFile scene = _gameResourceProvider.GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath("y01", "1"));
            _gameResourceProvider.GetGameResourceFile<NavFile>(FileConstants.GetNavFileVirtualPath("y01", "1"));
            _sceneManager.PrepareNativeArchiveQueryPublication()?.Commit();
            return _sceneManager.ReadNativeGhostSceneObjects(scene);
        }

        private static NativeArchiveQueryScene CaptureGhostNativeQueryScene(GhostHuntRound round)
        {
            ScnSceneInfo info = round.NativeQuerySceneInfo;
            return new NativeArchiveQueryScene
            {
                City = info.CityName,
                Room = info.SceneName,
                Records = round.CaptureNativeObjectQueryRecords(),
            };
        }

        private void BeginGhostNativeFrame(MiniGameScreen screen, GhostHuntRound round)
        {
            if (screen == null || !screen.IsOpen || !ReferenceEquals(_miniGameHost?.Current, screen) ||
                _sceneManager.GetCurrentScene() is not { } scene)
                return;
            int current = _playerActorManager.GetPlayerActorId();
            var entity = scene.GetActorGameEntity(current);
            if (entity.IsNullOrDisposed() || !NativeMainActorPoseState.IsMainRole(current))
                throw new NotSupportedException("Native Ghost frame entry requires an actual main-role binding.");
            // Validate external resources before publishing a new frame/domain.
            SceFile source = _gameResourceProvider.GetGameResourceFile<SceFile>(
                FileConstants.GetSceneSceFileVirtualPath("y01"));
            var poses = _playerActorManager.NativePoses;
            NativePlayerEntryPose pose = poses.Read(current);
            float physicalYaw = -entity.Transform.EulerAngles.y;
            if (!pose.NativeYawDegrees.HasValue || Quaternion.Angle(entity.Transform.Rotation,
                    Quaternion.Euler(0f, -pose.NativeYawDegrees.Value, 0f)) > .001f)
                poses.SetNativeYaw(current, physicalYaw, compatible: true);

            _ghostNativeFrameScreen = screen;
            _ghostNativeFrameRound = round;
            _ghostNativeFrameScene = scene;
            _ghostNativeFrameRoleId = current;
            _ghostNativeClosingQueryScene = null;
            _ghostNativeQuerySampler = () =>
            {
                if (!IsGhostNativeFrame(screen, round))
                    throw new InvalidOperationException("Native Ghost query sampler no longer owns the current scene.");
                return CaptureGhostNativeQueryScene(round);
            };
            _sceneManager.NativeArchiveQuerySceneProvider = _ghostNativeQuerySampler;
            screen.Closing += interrupted =>
            {
                if (!interrupted && ReferenceEquals(_ghostNativeFrameScreen, screen) &&
                    ReferenceEquals(_ghostNativeFrameRound, round) &&
                    ReferenceEquals(_ghostNativeFrameScene, _sceneManager.GetCurrentScene()) &&
                    _gameStateManager.GetCurrentState() == GameState.UI)
                    _ghostNativeClosingQueryScene = CaptureGhostNativeQueryScene(round);
            };
            // A SceneLoad422657 invokes PlayerMgr.OnSceneChanged40C60B:
            // all five main roles receive SetNavigation(0) before editing.
            // The virtual frame owns that layer; keep frozen world entities
            // and their incoming navigation/rawY untouched.
            _ghostNativeFrameLayer = 0;
            _ghostNativeFrameStarted = false;
            // Native SceneLoad ends with EnableControl(1), independently of
            // the entering world's dialogue input value.
            round.SetNativeFrameInput(true);
            _playerGamePlayManager.InvalidateWorldInteractionWritersForNativeFrame();
            _ghostNativeWorldScriptSource = _scriptManager.CaptureNativeFrameSceneSource();
            _scriptManager.NativeInteractions.OnSceneChanged();
            // Actual y01.sce has no _y01_1 init block. Existing decoders retain
            // their original bytes; new scene calls use this current source.
            _scriptManager.LoadNativeFrameSceneSource(source, "y01.sce");
            _ghostNativeFrameScriptSource = _scriptManager.CaptureNativeFrameSceneSource();
        }

        private bool IsGhostNativeFrame(MiniGameScreen screen, GhostHuntRound round) =>
            screen != null && screen.IsOpen && ReferenceEquals(_miniGameHost?.Current, screen) &&
            ReferenceEquals(_ghostNativeFrameScreen, screen) && ReferenceEquals(_ghostNativeFrameRound, round) &&
            ReferenceEquals(_ghostNativeFrameScene, _sceneManager.GetCurrentScene()) &&
            _gameStateManager.GetCurrentState() == GameState.UI;

        private void PublishGhostNativeControl(MiniGameScreen screen, bool enabled)
        {
            if (!_applyingGhostScriptControl && IsGhostNativeFrame(screen, _ghostNativeFrameRound))
            {
                // Native Load/Start/fixed/outcome writers share the global
                // last-writer input byte. Update its data owner without world
                // PGP stop/actions or a GameState transition from this UI.
                _playerActorManager.Execute(new PlayerEnableInputCommand(enabled ? 1 : 0));
            }
        }

        private NativePlayerEntryPose CaptureGhostNativeFrameStart()
        {
            // Native Start selects0(copy=true) in the frame's role domain.
            // Frozen overworld entities/control binding stay untouched.
            var poses = _playerActorManager.NativePoses;
            poses.CopyRole(_ghostNativeFrameRoleId, 0);
            _ghostNativeFrameRoleId = 0;
            _ghostNativeFrameStarted = true;
            return poses.Read(0);
        }

        private int CommandPlayerActorId() => IsGhostNativeFrame(_ghostNativeFrameScreen, _ghostNativeFrameRound)
            ? _ghostNativeFrameRoleId : _playerActorManager.GetPlayerActorId();

        private bool ExecuteGhostNativeFrameCommand(MiniGameScreen screen, GhostHuntRound round, ICommand command)
        {
            if (!IsGhostNativeFrame(screen, round))
                return false;
            int current = _ghostNativeFrameRoleId;
            bool IsCurrent(int id) => id == -1 || id == current;
            var poses = _playerActorManager.NativePoses;
            switch (command)
            {
                case ActorSetTilePositionCommand tile when IsCurrent(tile.ActorId):
                    if (_ghostNativeFrameLayer != 0)
                        throw new NotSupportedException("Native Ghost frame tile writer requires its actual y01 layer0.");
                    NativePlayerEntryPose sampled = round.CaptureNativeFramePlayerPose();
                    float? logicalY = _ghostNativeFrameStarted
                        ? sampled.LogicalYGB : poses.Read(current).LogicalYGB;
                    round.SetNativeFramePlayerTile(tile.TileXPosition, tile.TileYPosition, logicalY);
                    return true;
                case ActorSetFacingDirectionCommand facing when IsCurrent(facing.ActorId):
                    // A43EA91 rejects directions outside0..7 without a write.
                    if (facing.Direction is < 0 or > 7)
                        return true;
                    float yaw = facing.Direction * 45f;
                    round.SetNativeFramePlayerYaw(yaw);
                    poses.SetNativeYaw(current, yaw);
                    return true;
                case ActorActivateCommand active when IsCurrent(active.ActorId):
                    round.SetNativeFramePlayerActive(active.IsActive != 0);
                    return true;
                case PlayerEnableInputCommand input:
                    _applyingGhostScriptControl = true;
                    try
                    {
                        round.SetNativeFrameInput(input.Enable == 1);
                    }
                    finally
                    {
                        _applyingGhostScriptControl = false;
                    }
                    // Keep the actual decoded command identity so script input
                    // cancellation does not lose its proper owner/baseline to
                    // an intervening synthetic native writer.
                    _playerActorManager.ExecuteNativeFrameInput(input);
                    return true;
                case TeamSetMembershipCommand membership:
                    _teamManager.SetNativeFrameMembership(membership.ActorId == -1 ? current : membership.ActorId, membership.IsIn, notify: true);
                    return true;
                case TeamAddOrRemoveActorCommand membership:
                    _teamManager.SetNativeFrameMembership(membership.ActorId == -1 ? current : membership.ActorId, membership.IsIn, notify: true);
                    return true;
                case TeamAddOrRemoveActorSilentlyCommand membership:
                    _teamManager.SetNativeFrameMembership(membership.ActorId == -1 ? current : membership.ActorId, membership.IsIn, notify: false);
                    return true;
                case ScriptVarSetMazeSwitchStatusCommand query:
                    var address = round.NativeQuerySceneInfo;
                    byte value = NativeArchiveQueryNames.Matches(query.SceneName, address.SceneName)
                        ? round.TryGetNativeObjectSwitch(query.ObjectId, out byte live) ? live : (byte)0
                        : NativeArchiveQueryValues.ReadSwitch(_sceneStateManager.NativeArchiveQueries,
                            address.CityName, query.SceneName, query.ObjectId);
                    _userVariableManager.Set(query.Variable, value);
                    return true;
                case ScriptVarSetObjectUsageStatusCommand query:
                    if (NativeArchiveQueryValues.TryReadChest(_sceneStateManager.NativeArchiveQueries,
                            round.NativeQuerySceneInfo.CityName, query.SceneName, query.ObjectId, out byte used))
                        _userVariableManager.Set(query.Variable, used);
                    return true;
                case SceneInitDivineTreeFlowerCommand:
                    _legacyCommandExecutor.ToggleNativeFrameDivineTreeFlower();
                    return true;
                default:
                    // A virtual CG scene must never send an unsupported actor
                    // or object command to the frozen q09 allocations. The
                    // shipped160 tails use the four native consumers above;
                    // broader frame consumers need their own native adapters.
                    if (GhostFrameWorldCommands.Contains(command.GetType()))
                        throw new NotSupportedException($"Native Ghost frame command has no scene adapter: {command.GetType().Name}");
                    return false;
            }
        }

        private void EndGhostNativeFrame(MiniGameScreen screen, GhostHuntRound round, bool interrupted)
        {
            if (!ReferenceEquals(screen, _ghostNativeFrameScreen))
                return;
            GameScene world = _ghostNativeFrameScene;
            NativeSceneScriptSource worldSource = _ghostNativeWorldScriptSource;
            NativeSceneScriptSource frameSource = _ghostNativeFrameScriptSource;
            NativeArchiveQueryScene closingScene = _ghostNativeClosingQueryScene;
            _ghostNativeClosingQueryScene = null;
            if (ReferenceEquals(_sceneManager.NativeArchiveQuerySceneProvider, _ghostNativeQuerySampler))
                _sceneManager.NativeArchiveQuerySceneProvider = null;
            _ghostNativeQuerySampler = null;
            int current = _ghostNativeFrameRoleId;
            bool started = _ghostNativeFrameStarted;
            _ghostNativeFrameStarted = false;
            _ghostNativeFrameScreen = null;
            _ghostNativeFrameRound = null;
            _ghostNativeFrameScene = null;
            _ghostNativeFrameRoleId = -1;
            _ghostNativeFrameLayer = -1;
            _ghostNativeWorldScriptSource = default;
            _ghostNativeFrameScriptSource = default;
            if (interrupted && world != null && ReferenceEquals(world, _sceneManager.GetCurrentScene()) &&
                _gameStateManager.GetCurrentState() != GameState.Combat)
            {
                NativeSceneScriptSource currentSource = _scriptManager.CaptureNativeFrameSceneSource();
                // Frame switches retain the world allocation. Restore only our
                // installed source; reset/load/replacement already owns any
                // different source. Combat restores through its battle handoff.
                if (frameSource.File != null && ReferenceEquals(currentSource.File, frameSource.File) &&
                    currentSource.Path == frameSource.Path)
                    _scriptManager.RestoreNativeFrameSceneSource(worldSource);
            }
            if (interrupted || world == null || round == null ||
                !ReferenceEquals(world, _sceneManager.GetCurrentScene()) ||
                _gameStateManager.GetCurrentState() != GameState.UI)
                return;
            try
            {
                if (closingScene == null)
                    throw new InvalidOperationException("Native Ghost closed without its pre-disposal archive sample.");
                _sceneStateManager.NativeArchiveQueries.Publish(closingScene.City, closingScene.Room, closingScene.Records);
                var address = world.GetSceneInfo();
                var poses = _playerActorManager.NativePoses;
                NativePlayerEntryPose stagePose = round.CaptureNativeFramePlayerPose();
                NativePlayerEntryPose poolPose = poses.Read(current);
                // Before the first Start there is no Stage-owned logicalY/heading.
                // The entering process role still owns those fields.
                NativePlayerEntryPose returningPose = started ? stagePose : new NativePlayerEntryPose(
                    stagePose.LogicalYGB ?? poolPose.LogicalYGB, stagePose.NativeYawDegrees ?? poolPose.NativeYawDegrees,
                    stagePose.NativeYawDegrees.HasValue ? stagePose.CompatibleHeading : poolPose.CompatibleHeading);
                poses.ApplyNativeFramePose(current, returningPose);
                // Native old CG type2 -> ordinary scene selects0(copy=true) while
                // loading. Establish that exact role copy before modern world
                // rebinding can conservatively discard a different role's rawY.
                poses.CopyRole(current, 0);
                _playerActorManager.SelectNativeFrameReturnRoleZero();
                // A normal frame0 close performs a real reload, including object
                // OnLoad and scene-script source replacement, rather than resuming
                // the hidden world's old model allocations.
                GameScene restored = _sceneManager.LoadScene(address.CityName, address.SceneName, saveCurrentScene: false);
                if (returningPose.NativeYawDegrees is { } yaw &&
                    restored.GetActorGameEntity(0) is { } entity && !entity.IsNullOrDisposed())
                    entity.Transform.Rotation = Quaternion.Euler(0f, -yaw, 0f);
                Execute(new ActorChangeTransparencyCommand(0, 1f));
                Execute(new ActorSetTilePositionCommand(0, 195, 88));
                _cameraManager.BindGhostNativePlayer();
                Execute(new PlayerEnableInputCommand(1));
            }
            catch (Exception error)
            {
                if (!_saveManager.TryRecoverFromSceneInitializationFailure(error))
                    Execute(new GameSwitchToMainMenuCommand());
                throw;
            }
        }
    }
}
#endif
