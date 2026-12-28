// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game
{
    using System;
    using System.Collections;
    using System.Linq;
    using System.Text;
    using Actor.Controllers;
    using Audio;
    using Camera;
    using Command;
    using Command.Extensions;
    using Constants;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Utilities;
    using Data;
    using Dev;
    using Effect;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Coroutine;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Services;
    using Engine.Utilities;
    using GamePlay;
    using GameSystems.Caption;
    using GameSystems.Battle;
    using GameSystems.Dialogue;
    using GameSystems.Favor;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using GameSystems.Minimap;
    using GameSystems.Rest;
    using GameSystems.Team;
    using GameSystems.Trading;
    using GameSystems.WorldMap;
    using Input;
    using IngameDebugConsole;
    using Rendering.Toon;
    using Rendering.Water;
    using Scene;
    using Script;
    using Script.Patcher;
    using Settings;
    using State;
    using TMPro;
    using UI;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.Rendering;
    using UnityEngine.UI;
    using UnityEngine.Video;
    using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;
    using Video;
    using PostProcessManager = Effect.PostProcessing.PostProcessManager;

#if PAL3A
    using GameSystems.Task;
#endif

    /// <summary>
    /// Pal3 game model
    /// </summary>
    public sealed partial class Pal3 : Singleton<Pal3>
    {
        // Camera
        [SerializeField] private UnityEngine.Camera mainCamera;
        [SerializeField] private Image curtainImage;

        // Audio
        [SerializeField] private AudioSource musicSource;

        // Video
        [SerializeField] private Canvas videoPlayerCanvas;
        [SerializeField] private VideoPlayer videoPlayer;

        // Information
        [SerializeField] private CanvasGroup noteCanvasGroup;
        [SerializeField] private TextMeshProUGUI noteText;
        [SerializeField] private CanvasGroup miniMapCanvasGroup;
        [SerializeField] private Image miniMapImage;

        // Dialogue
        [SerializeField] private CanvasGroup dialogueCanvasGroup;
        [SerializeField] private Image dialogueBackgroundImage;
        [SerializeField] private Image dialogueAvatarImageLeft;
        [SerializeField] private Image dialogueAvatarImageRight;
        [SerializeField] private TextMeshProUGUI dialogueTextLeft;
        [SerializeField] private TextMeshProUGUI dialogueTextRight;
        [SerializeField] private TextMeshProUGUI dialogueTextDefault;
        [SerializeField] private Canvas dialogueSelectionButtonsCanvas;
        [SerializeField] private GameObject dialogueSelectionButtonPrefab;

        // Caption
        [SerializeField] private Image captionImage;

        // Debug
        [SerializeField] private TextMeshProUGUI debugInfo;
        [SerializeField] private FpsCounter fpsCounter;

        // WorldMap
        [SerializeField] private CanvasGroup worldMapCanvasGroup;
        [SerializeField] private GameObject worldMapRegionButtonPrefab;
        [SerializeField] private GameObject worldMapBackground;

        // Main menu
        [SerializeField] private CanvasGroup mainMenuCanvasGroup;
        [SerializeField] private TMP_FontAsset menuFont;

        // Touch control
        [SerializeField] private Canvas touchControlUI;

        // Event system
        [SerializeField] private EventSystem eventSystem;

        // Post-processing
        [SerializeField] private VolumeProfile postProcessProfile;

        // Global texture cache store
        private readonly ITextureCache _textureCache = new TextureCache();

        // Core game systems and components
        private CommandDispatcher<ICommand> _commandDispatcher;
        private GameTimeProvider _gameTimeProvider;
        private GameSettings _gameSettings;
        private ICpkFileSystem _fileSystem;
        private GameResourceProvider _gameResourceProvider;
        private IPhysicsManager _physicsManager;
        private FileSystemCacheManager _fileSystemCacheManager;
        private PlayerInputActions _inputActions;
        private InputManager _inputManager;
        private GamepadFeedback _gamepadFeedback;
        private GameStateManager _gameStateManager;
        private SceneStateManager _sceneStateManager;
        private UserVariableManager _userVariableManager;
        private IPalScriptPatcher _scriptPatcher;
        private ISceCommandPreprocessor _commandPreprocessor;
        private ScriptManager _scriptManager;
        private VideoManager _videoManager;
        private SceneManager _sceneManager;
        private CameraManager _cameraManager;
        private AudioManager _audioManager;
        private PlayerActorManager _playerActorManager;
        private InventoryManager _inventoryManager;
        private TradingManager _tradingManager;
        private DialogueManager _dialogueManager;
        private PostProcessManager _postProcessManager;
        private EffectManager _effectManager;
        private MinimapManager _minimapManager;
        private TouchControlUIManager _touchControlUIManager;
        private PlayerGamePlayManager _playerGamePlayManager;
        private TeamManager _teamManager;
        private PlayerProgressManager _playerProgressManager;
        private HotelManager _hotelManager;
        private InformationManager _informationManager;
        private WorldMapManager _worldMapManager;
        private FavorManager _favorManager;
        private CaptionRenderer _captionRenderer;
        private CursorManager _cursorManager;
        private SaveManager _saveManager;
        private RenderingSettingsManager _renderingSettingsManager;
        private BattleManager _battleManager;
        private MiniGameHost _miniGameHost;
        private BattleCoordinator _battleCoordinator;

#if PAL3 // PAL3 specific components
        private GameSystems.Special.SceneChallengeManager _sceneChallenges;
        private AppraisalsMiniGame _appraisalsMiniGame;
        private SailingMiniGame _sailingMiniGame;
        private HideFightMiniGame _hideFightMiniGame;
        private EncampMiniGame _encampMiniGame;
        private SkiMiniGame _skiMiniGame;
        private SwatAFlyMiniGame _swatAFlyMiniGame;
        private CaveExperienceMiniGame _caveExperienceMiniGame;
#elif PAL3A // PAL3A specific components
        private GhostHuntingMiniGame _ghostHuntingMiniGame;
        private Pal3ALegacyCommandExecutor _legacyCommandExecutor;
        private SkyboxEffectManager _skyboxEffects;
        private TaskManager _taskManager;
#endif

        // Dev tools
        private MainMenu _mainMenu;

        private IDisposable[] _allDisposableServices;
        private ToonCameraLighting _toonCameraLighting;
        private WaterReflectionController _waterReflectionController;
        private bool _wasCameraSuspendedByPause;

        private void OnEnable()
        {
            // Static fields survive a new Play session when domain reload is disabled.
            PalScriptRunner.TraceCommands = false;
            EngineLogger.Log("Game setup and initialization started...");

            // These are services initialized and registered by the GameResourceInitializer. <see cref="Game"/>
            _gameSettings = Requires.IsNotNull(ServiceLocator.Instance.Get<GameSettings>(), nameof(GameSettings));
            Time.timeScale = _gameSettings.GameSpeed;
            _gameSettings.OnGameSettingsChanged += OnGameSettingsChanged;

            _fileSystem = Requires.IsNotNull(ServiceLocator.Instance.Get<ICpkFileSystem>(), nameof(ICpkFileSystem));
            _gameResourceProvider = Requires.IsNotNull(ServiceLocator.Instance.Get<GameResourceProvider>(), nameof(GameResourceProvider));
            _gameResourceProvider.UseTextureCache(_textureCache);
            if (_gameResourceProvider.GetMaterialManager().UsesToonRendering)
            {
                _toonCameraLighting = ToonCameraLighting.Attach(mainCamera, _gameSettings);
            }

            _commandPreprocessor = Requires.IsNotNull(ServiceLocator.Instance.Get<ISceCommandPreprocessor>(), nameof(ISceCommandPreprocessor));

            ITextureFactory textureFactory = Requires.IsNotNull(ServiceLocator.Instance.Get<ITextureFactory>(), nameof(ITextureFactory));
            ISceCommandParser sceCommandParser = Requires.IsNotNull(ServiceLocator.Instance.Get<ISceCommandParser>(), nameof(ISceCommandParser));
            ISceneObjectFactory sceneObjectFactory = Requires.IsNotNull(ServiceLocator.Instance.Get<ISceneObjectFactory>(), nameof(ISceneObjectFactory));

            ICommandExecutorRegistry<ICommand> commandExecutorRegistry = CommandExecutorRegistry<ICommand>.Instance;

            ServiceLocator.Instance.Register<ICommandExecutorRegistry<ICommand>>(commandExecutorRegistry);

            ServiceLocator.Instance.Register(_commandDispatcher =
                new CommandDispatcher<ICommand>(commandExecutorRegistry)
            );

            ServiceLocator.Instance.Register<IGameTimeProvider>(_gameTimeProvider =
                GameTimeProvider.Instance
            );

            IGameEntity cameraEntity = new GameEntity(mainCamera.gameObject);

            ServiceLocator.Instance.Register<IPhysicsManager>(_physicsManager =
                new PhysicsManager(mainCamera));

            ServiceLocator.Instance.Register(_fileSystemCacheManager =
                new FileSystemCacheManager(_fileSystem)
            );

            ServiceLocator.Instance.Register(_inputActions =
                new PlayerInputActions()
            );

            _gamepadFeedback = new GamepadFeedback();
            ServiceLocator.Instance.Register(_inputManager =
                new InputManager(_inputActions)
            );

            ServiceLocator.Instance.Register<IUserVariableStore<ushort, int>>(_userVariableManager =
                new UserVariableManager()
            );

            ServiceLocator.Instance.Register(_scriptPatcher =
                InventoryScriptPatcher.Load(new PalScriptPatcher(),
                    System.IO.Path.Combine(Application.persistentDataPath, InventoryScriptPatcher.FileName),
                    itemId => itemId > 0 && _gameResourceProvider.GetGameItemInfos().ContainsKey(itemId))
            );

            ServiceLocator.Instance.Register(_scriptManager =
                new ScriptManager(_gameResourceProvider,
                    _userVariableManager,
                    sceCommandParser,
                    _scriptPatcher)
            );

            ServiceLocator.Instance.Register(_playerActorManager =
                new PlayerActorManager(_scriptManager)
            );

            ServiceLocator.Instance.Register(_gameStateManager =
                new GameStateManager(_inputManager, _scriptManager)
            );

            _gameTimeProvider.PauseRequested = () => _mainMenu?.SuspendsScripts == true ||
                _worldMapManager?.IsVisible() == true || _miniGameHost?.Current != null;
            _scriptManager.SuspendUpdates = () => _gameStateManager.GetCurrentState() == GameState.Combat ||
                _battleCoordinator?.IsWaitingForDestinationScene == true || _gameTimeProvider.IsPaused;

            ServiceLocator.Instance.Register(_sceneStateManager =
                new SceneStateManager());

            ServiceLocator.Instance.Register(_sceneManager =
                new SceneManager(_gameResourceProvider,
                    sceneObjectFactory,
                    _sceneStateManager,
                    _scriptManager,
                    cameraEntity)
            );

            ServiceLocator.Instance.Register(_inventoryManager =
                new InventoryManager(_gameResourceProvider)
            );

            ServiceLocator.Instance.Register(_tradingManager =
                new TradingManager(_gameResourceProvider, _inventoryManager, () => _mainMenu)
            );

            ServiceLocator.Instance.Register(_teamManager =
                new TeamManager(_playerActorManager, _sceneManager, _gameResourceProvider)
            );

            ServiceLocator.Instance.Register(_playerProgressManager =
                new PlayerProgressManager(_gameResourceProvider, _teamManager, _inventoryManager));
            _playerProgressManager.WeaponChanged += RefreshSceneWeapon;
            _playerActorManager.LeaderSelected += OnLeaderSelected;

            ServiceLocator.Instance.Register(_touchControlUIManager =
                new TouchControlUIManager(_gameResourceProvider, _sceneManager,
                    _gameStateManager, _playerActorManager, _playerProgressManager, touchControlUI, menuFont)
            );

            ServiceLocator.Instance.Register(_favorManager =
                new FavorManager()
            );

            ServiceLocator.Instance.Register(_videoManager =
                new VideoManager(_gameResourceProvider,
                    _gameStateManager,
                    _inputActions,
                    videoPlayerCanvas,
                    videoPlayer,
                    _gameSettings.Progress.MarkMovie,
                    menuFont,
                    _gameSettings)
            );

            ServiceLocator.Instance.Register(_audioManager =
                new AudioManager(cameraEntity,
                    _gameResourceProvider,
                    _sceneManager,
                    musicSource,
                    _gameSettings)
            );

            ServiceLocator.Instance.Register(_captionRenderer =
                new CaptionRenderer(_gameResourceProvider,
                    _inputActions,
                    captionImage)
            );

            ServiceLocator.Instance.Register(_worldMapManager =
                new WorldMapManager(eventSystem,
                    _gameStateManager,
                   _sceneManager,
                   _inputManager,
                   _scriptManager,
                   _gameResourceProvider,
                   worldMapCanvasGroup,
                   worldMapRegionButtonPrefab,
                   worldMapBackground)
            );

            ServiceLocator.Instance.Register(_postProcessManager =
                new PostProcessManager(postProcessProfile, mainCamera, GetDepthOfField)
            );

            // Bind after post-processing has installed the camera's distortion component.
            if (_toonCameraLighting != null)
            {
                _waterReflectionController = WaterReflectionController.Attach(mainCamera, _gameSettings);
                _waterReflectionController.BindSceneManager(_sceneManager);
            }

            ServiceLocator.Instance.Register(_effectManager =
                new EffectManager(_gameResourceProvider, _sceneManager)
            );

            ServiceLocator.Instance.Register(_renderingSettingsManager =
                new RenderingSettingsManager(_gameSettings, mainCamera, () => _postProcessManager.RequiresPostProcessing)
            );

#if UNITY_STANDALONE || UNITY_EDITOR
            ServiceLocator.Instance.Register(_cursorManager =
                new CursorManager(_gameResourceProvider)
            );
#endif

#if PAL3 || PAL3A
            var miniGameContext = new MiniGames.MiniGameContext(new GameMiniGameEconomy(_inventoryManager),
                new GameMiniGameParty(_teamManager, _playerProgressManager, _favorManager), new global::Pal3.MiniGames.MiniGameOptions());
            miniGameContext.PlaySound = name => _audioManager.Execute(new PlaySfxCommand(name, 1));
            miniGameContext.LoopSound = _audioManager.BeginMiniGameSound;
            miniGameContext.Music = _audioManager.BeginMiniGameMusic;
#if PAL3
            miniGameContext.CaptureFlyBackground = () => MiniGames.MiniGameWorldSnapshot.Capture(mainCamera);
            miniGameContext.EncampInputDevice = _inputManager.GetLastActiveInputDevice;
            miniGameContext.EncampSeed = Scene.SceneObjects.NativeType17Random.Seed;
            miniGameContext.EncampNext = Scene.SceneObjects.NativeType17Random.Next;
            miniGameContext.EncampUiMilliseconds = () => unchecked((uint)Environment.TickCount);
            miniGameContext.EncampSeedMilliseconds = miniGameContext.EncampUiMilliseconds;
            miniGameContext.EncampActorEmissiveFactor = () =>
            {
                var scene = _sceneManager.GetCurrentScene() ?? throw new InvalidOperationException("Encampment requires its entry scene lighting.");
                var info = scene.GetSceneInfo();
                return info.LightMap != 1 || info.Is("m19", null) || info.Is("m20", null) || info.Is("m25", null) ? .7f : 0f;
            };
#elif PAL3A
            miniGameContext.TaskCompleted = id => Execute(new TaskCompleteCommand(id));
            miniGameContext.PrepareGhostNativeScene = PrepareGhostNativeScene;
            miniGameContext.BeginGhostNativeFrame = BeginGhostNativeFrame;
            miniGameContext.GhostNativeControlChanged = PublishGhostNativeControl;
            miniGameContext.EndGhostNativeFrame = EndGhostNativeFrame;
            miniGameContext.AllowGhostWorldReturn = () => _sceneManager.GetCurrentScene() != null &&
                _gameStateManager.GetCurrentState() != GameState.Combat && _mainMenu?.IsInInitView != true;
            miniGameContext.PrepareGhostCombatReturn = requester =>
            {
                if (requester == null || !requester.IsOpen || !ReferenceEquals(_miniGameHost?.Current, requester) ||
                    !ReferenceEquals(_ghostNativeFrameScreen, requester) ||
                    !ReferenceEquals(_ghostNativeFrameScene, _sceneManager.GetCurrentScene()) ||
                    _gameStateManager.GetCurrentState() != GameState.Combat)
                    return null;
                var world = _ghostNativeFrameScene;
                var scripts = _scriptManager;
                var worldSource = _ghostNativeWorldScriptSource;
                return _battleCoordinator?.CaptureNativeGhostBattleReturn(() =>
                {
                    // Battle retains the modern overworld allocation. Restore
                    // only its SCE source; no CG normal-close reload or pool
                    // reset may discard the real battle waiter/decoder.
                    if (ReferenceEquals(_sceneManager.GetCurrentScene(), world) &&
                        ReferenceEquals(_scriptManager, scripts))
                        scripts.RestoreNativeFrameSceneSource(worldSource);
                });
            };
            miniGameContext.ExecuteGhostNativeFrameCommand = ExecuteGhostNativeFrameCommand;
            miniGameContext.GhostPlayerContactAllowed = requester =>
                requester != null && requester.IsOpen && ReferenceEquals(_miniGameHost?.Current, requester) &&
                _sceneManager.GetCurrentScene() != null && _gameStateManager.GetCurrentState() == GameState.UI &&
                _scriptManager.NativeInteractions.IsContactClear;
            miniGameContext.UpdateGhostInteractionRegistry = requester =>
            {
                if (requester != null && requester.IsOpen && ReferenceEquals(_miniGameHost?.Current, requester) &&
                    _sceneManager.GetCurrentScene() != null && _gameStateManager.GetCurrentState() == GameState.UI)
                    _scriptManager.NativeInteractions.Update();
            };
            miniGameContext.CaptureGhostPlayerEntryPose = requester =>
            {
                if (requester == null || _miniGameHost?.Current != requester || !requester.IsOpen)
                    return default;
                var scene = _sceneManager.GetCurrentScene();
                if (scene == null)
                    return default;
                if (ReferenceEquals(_ghostNativeFrameScreen, requester) && ReferenceEquals(_ghostNativeFrameScene, scene))
                    return CaptureGhostNativeFrameStart();
                int current = _playerActorManager.GetPlayerActorId();
                var entity = scene.GetActorGameEntity(current);
                if (entity.IsNullOrDisposed())
                    return default;
                var poses = _playerActorManager.NativePoses;
                var state = poses.Read(current);
                float physicalYaw = -entity.Transform.EulerAngles.y;
                if (!state.NativeYawDegrees.HasValue || Quaternion.Angle(entity.Transform.Rotation,
                        Quaternion.Euler(0f, -state.NativeYawDegrees.Value, 0f)) > .001f)
                    poses.SetNativeYaw(current, physicalYaw, compatible: true);
                // True native Start40D3CF(0,true), not constructor/edit preview.
                Execute(new ActorEnablePlayerControlCommand(0));
                return poses.Read(0);
            };
#endif
            var miniGames = _miniGameHost = new MiniGameHost(_gameResourceProvider, _gameStateManager, _scriptManager, menuFont, eventSystem, miniGameContext, _gameSettings.Progress);
            ServiceLocator.Instance.Register(miniGames);
#endif

#if PAL3
            ServiceLocator.Instance.Register(_appraisalsMiniGame =
                new AppraisalsMiniGame(miniGames, _userVariableManager)
            );
            ServiceLocator.Instance.Register(_sailingMiniGame =
                new SailingMiniGame(_gameResourceProvider, _sceneManager, _gameStateManager, _scriptManager,
                    _playerActorManager, menuFont)
            );
            ServiceLocator.Instance.Register(_hideFightMiniGame =
                new HideFightMiniGame(_userVariableManager)
            );
            ServiceLocator.Instance.Register(_encampMiniGame =
                new EncampMiniGame(miniGames)
            );
            ServiceLocator.Instance.Register(_skiMiniGame =
                new SkiMiniGame(miniGames)
            );
            ServiceLocator.Instance.Register(_swatAFlyMiniGame =
                new SwatAFlyMiniGame(miniGames)
            );
            ServiceLocator.Instance.Register(_caveExperienceMiniGame =
                new CaveExperienceMiniGame()
            );
#elif PAL3A
            ServiceLocator.Instance.Register(new FortuneTellingMiniGame(miniGames, _userVariableManager));
            ServiceLocator.Instance.Register(_skyboxEffects = new SkyboxEffectManager(_gameResourceProvider, mainCamera));
            ServiceLocator.Instance.Register(_ghostHuntingMiniGame =
                new GhostHuntingMiniGame(miniGames)
            );
            ServiceLocator.Instance.Register(_taskManager =
                new TaskManager(_gameResourceProvider)
            );
#endif

            ServiceLocator.Instance.Register(_cameraManager =
                new CameraManager(_inputActions,
                    _sceneManager,
                    _gameStateManager,
                    _playerActorManager,
                    mainCamera,
                    cameraEntity.Transform,
                    _touchControlUIManager,
                    curtainImage,
                    _scriptManager,
                    _gameSettings,
                    _inputManager,
                    _renderingSettingsManager.Upscaling.ResetMainHistory)
            );

            ServiceLocator.Instance.Register(_playerGamePlayManager =
                new PlayerGamePlayManager(_gameResourceProvider,
                    _gameStateManager,
                    _playerActorManager,
                    _teamManager,
                    _playerProgressManager,
                    _inputActions,
                    _sceneManager,
                    _cameraManager,
                    _physicsManager)
            );

            ServiceLocator.Instance.Register(_minimapManager =
                new MinimapManager(_gameResourceProvider, cameraEntity.Transform,
                    _sceneManager,
                    miniMapCanvasGroup,
                    miniMapImage,
                    new MinimapTextureCreator(textureFactory))
            );

            ServiceLocator.Instance.Register(_informationManager =
                new InformationManager(_gameSettings,
                    fpsCounter,
                    noteCanvasGroup,
                    noteText,
                    debugInfo,
                    _gameResourceProvider,
                    IsMiniGameActive)
            );

            ServiceLocator.Instance.Register(_dialogueManager =
                new DialogueManager(_gameResourceProvider,
                    _gameStateManager,
                    _sceneManager,
                    _scriptManager,
                    _inputManager,
                    eventSystem,
                    dialogueCanvasGroup,
                    dialogueBackgroundImage,
                    dialogueAvatarImageLeft,
                    dialogueAvatarImageRight,
                    dialogueTextLeft,
                    dialogueTextRight,
                    dialogueTextDefault,
                    dialogueSelectionButtonsCanvas,
                    dialogueSelectionButtonPrefab)
            );

            ServiceLocator.Instance.Register(_battleManager =
                new BattleManager(_gameResourceProvider, _sceneManager, _audioManager, _gameSettings, _gameStateManager,
                    new BattleProgress(_teamManager, _playerProgressManager, _inventoryManager, _favorManager),
                    ServiceLocator.Instance.Get<BattleStartupCache>())
            );

            ServiceLocator.Instance.Register(_battleCoordinator =
                new BattleCoordinator(_gameResourceProvider,
                    _gameSettings,
                    _battleManager,
                    _playerActorManager,
                    _audioManager,
                    _sceneManager,
                    _gameStateManager,
                    _scriptManager,
                    () => _mainMenu?.IsOpen == true)
            );
            _gameStateManager.HoldsCombatState = () => _battleCoordinator.HasActiveBattle;

            ServiceLocator.Instance.Register(_saveManager =
                new SaveManager(_sceneManager,
                    _gameResourceProvider,
                    _gameStateManager,
                    _playerActorManager,
                    _teamManager,
                    _inventoryManager,
                    _playerProgressManager,
                    _sceneStateManager,
                    _worldMapManager,
                    _userVariableManager,
                    _scriptManager,
                    _favorManager,
#if PAL3A
                    _taskManager,
#endif
                    _cameraManager,
                    _audioManager,
                    _postProcessManager)
            );

            ServiceLocator.Instance.Register(_mainMenu =
                new MainMenu(_gameSettings,
                    _renderingSettingsManager.DisplaySettings,
                    _inputManager,
                    _sceneManager,
                    _gameStateManager,
                    _userVariableManager,
                    _scriptManager,
                    _teamManager,
                    _playerProgressManager,
                    _inventoryManager,
                    _gameResourceProvider,
                    _saveManager,
                    mainMenuCanvasGroup,
                    menuFont,
                    eventSystem)
            );

#if PAL3A
            ServiceLocator.Instance.Register(_legacyCommandExecutor =
                new Pal3ALegacyCommandExecutor(_gameResourceProvider, _sceneManager, _sceneStateManager, _mainMenu));
            var titles = new GameSystems.Special.TitleAchievementManager(
                GameSystems.Special.TitleAchievementRules.Parse(_gameResourceProvider.ReadBaseDataText(@"datascript\NameSys.txt")),
                item => _inventoryManager.TryAdd(item, 1));
            titles.TrackFieldEvents(_inventoryManager, _playerProgressManager, _playerGamePlayManager);
            _battleManager.TrackTitleProgress(titles, _inventoryManager);
            miniGameContext.GhostLevelWon = _gameSettings.Progress.RecordGhostWin;
            miniGameContext.BeginGhostAllClear = () =>
            {
                long generation = titles.Generation;
                return () =>
                {
                    if (titles.Generation != generation)
                        return;
                    titles.RecordEvent(27);
                    Execute(new TaskCompleteCommand("041"));
                };
            };
            ServiceLocator.Instance.Register(titles);
#endif
            ServiceLocator.Instance.Register(new GameSystems.Special.CraftingManager(_gameResourceProvider, _inventoryManager,
                _playerProgressManager, _teamManager, _favorManager,
#if PAL3A
                _userVariableManager,
#endif
                () => _mainMenu));
            ServiceLocator.Instance.Register(new GameSystems.Presentation.ScriptViewManager(_gameStateManager, _mainMenu, _worldMapManager, miniGames));

#if PAL3
            ServiceLocator.Instance.Register(_sceneChallenges = new GameSystems.Special.SceneChallengeManager(
                _sceneManager, _scriptManager, _gameStateManager, _playerActorManager, _inventoryManager, CreateSceneChallengeHud(), _gameSettings.Progress));
            ServiceLocator.Instance.Register(_mainMenu.TitleReplays = new TitleReplayManager(
                _gameResourceProvider, _gameStateManager, _scriptManager, _sceneManager, _teamManager,
                _playerGamePlayManager, _sceneChallenges, _saveManager, _audioManager, _gameSettings.Progress, menuFont, eventSystem));
            ServiceLocator.Instance.Register(new GameSystems.Special.PawnshopManager(_gameResourceProvider, _inventoryManager,
                _userVariableManager, () => _mainMenu));
#endif

            ServiceLocator.Instance.Register(_hotelManager =
                new HotelManager(_userVariableManager,
                    _scriptManager,
                    _sceneManager,
                    _gameResourceProvider,
                    _inventoryManager,
                    _teamManager,
                    _playerProgressManager,
                    _gameStateManager,
                    _cameraManager,
                    () => _mainMenu)
            );

            _allDisposableServices = ServiceLocator.Instance.GetAllRegisteredServices().OfType<IDisposable>().Distinct().ToArray();

            DebugLogManager.Instance.OnLogWindowShown += OnDebugWindowShown;
            DebugLogManager.Instance.OnLogWindowHidden += OnDebugWindowHidden;

            DebugLogConsole.AddCommand("info", "Get current game info.", PrintCurrentGameInfo);
            DebugLogConsole.AddCommand<bool>("Script.Trace", "Log each script command and its JSON arguments.",
                enabled =>
                {
                    PalScriptRunner.TraceCommands = enabled;
                    EngineLogger.Log($"Script.Trace = {enabled}");
                });

            DisableInGameDebugConsoleButtonNavigation();

            Application.lowMemory += OnLowMemory;
            EngineLogger.Log("Game initialized");
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                _saveManager?.FlushAutoSave();
                CancelHeldInput();
            }
            _gameResourceProvider?.CancelUploadObservation();
            _renderingSettingsManager?.SetPaused(paused);
            _gamepadFeedback?.SetPaused(paused);
        }

        private void CancelHeldInput()
        {
            _videoManager?.CancelSkipHold();
#if PAL3
            _sailingMiniGame?.ClearHeldInputs();
#endif
        }

        private (DepthOfFieldQuality Mode, Vector3 Focus) GetDepthOfField()
        {
            if (_gameSettings.DepthOfField == DepthOfFieldQuality.Off || !_gameSettings.DepthOfFieldAvailable ||
                _gameStateManager.GetCurrentState() is not (GameState.Gameplay or GameState.Cutscene or GameState.Debug) ||
                _sceneManager.IsOverworldSuspendedForBattle || _sceneManager.GetCurrentScene() == null ||
                _mainMenu?.IsInInitView == true || IsMiniGameActive() ||
                _cameraManager?.GetDepthOfFieldFocus(_dialogueManager?.FocusSpeakerId) is not { } focus)
                return default;

            return (_gameSettings.DepthOfField, focus);
        }

        private bool IsMiniGameActive()
        {
#if PAL3
            if (_sailingMiniGame?.IsRunning == true || _sceneChallenges?.IsActive == true ||
                _saveManager?.IsTitleReplayActive == true || _mainMenu?.IsPawnshopOpen == true)
                return true;
#endif
            return _miniGameHost?.Current != null;
        }

        private void OnApplicationQuit() => _saveManager?.FlushAutoSave();

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
            {
                CancelHeldInput();
                _gameResourceProvider?.CancelUploadObservation();
                _gamepadFeedback?.Disable();
            }
        }

        internal static Pal3 Current => ExistingInstance;

        // Camera.main excludes disabled cameras. Snapshots still need the original view while a menu covers it.
        internal static UnityEngine.Camera WorldCamera => Current != null ? Current.mainCamera : UnityEngine.Camera.main;

        internal static bool IsReloading
        {
            get; private set;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ResetReloadState() => IsReloading = false;

        internal void Reload()
        {
            if (IsReloading)
                return;

            // Both singletons normally persist. Retire them with the scene so OnDisable
            // releases the current services before the next resource initializer runs.
            var scene = UnitySceneManager.GetActiveScene();
            if (UnitySceneManager.LoadSceneAsync(scene.path) == null)
                return;

            UnitySceneManager.MoveGameObjectToScene(gameObject, scene);
            UnitySceneManager.MoveGameObjectToScene(ServiceLocator.Instance.gameObject, scene);
            IsReloading = true;
            mainMenuCanvasGroup.interactable = false;
        }

        private void Start()
        {
            EngineLogger.Log("Game started");

            _mainMenu.ShowInitView();
            if (IsReloading)
            {
                ResetReloadState();
                return;
            }

#if !UNITY_EDITOR
            // Check latest version and notify if a newer version is found.
            StartCoroutine(CheckLatestVersionAndNotifyAsync());
#endif
        }

        private IEnumerator CheckLatestVersionAndNotifyAsync()
        {
            yield return CoroutineYieldInstruction.WaitForSeconds(1f);
            yield return GithubReleaseVersionFetcher.GetLatestReleaseVersionAsync(GameConstants.GithubRepoOwner, GameConstants.GithubRepoName,
                latestVersion =>
                {
                    if (!string.IsNullOrEmpty(latestVersion) &&
                        CoreUtility.IsVersionGreater(latestVersion.Replace("v", "", StringComparison.OrdinalIgnoreCase), Application.version))
                    {
                        Execute(
#if UNITY_IOS
                            new UIDisplayNoteCommand($"检测到新版本：{latestVersion}，请用TestFlight应用更新。")
#else
                            new UIDisplayNoteCommand($"检测到新版本：{latestVersion}，请在讨论群内或者Github下载。")
#endif
                        );
                    }
                });
        }

        /// <summary>
        /// Main game loop.
        /// </summary>
        private void Update()
        {
            var deltaTime = Time.deltaTime;
            _gameTimeProvider.Tick(deltaTime, Time.unscaledDeltaTime);
            // Unity has processed the previous frame's Destroy calls. Collect before
            // scene scripts and fade coroutines can uncover the new scene.
            if (_sceneManager.CollectionPending)
                _sceneManager.CollectRetiredScene(_cameraManager.IsCurtainOpaque);

            _gameResourceProvider.UpdateSceneUploads();

            GameState currentState = _gameStateManager.GetCurrentState();
            if (currentState == GameState.VideoPlaying)
                _videoManager.UpdateSkip();
            bool allowFeedback = _gameSettings.GamepadVibration && Application.isFocused &&
                !_gameTimeProvider.IsPaused && currentState is GameState.Gameplay or GameState.Cutscene or GameState.Combat;
            _gamepadFeedback.Update(allowFeedback, Time.realtimeSinceStartupAsDouble);
            // Save slots count active wall time, even when gameplay runs at double speed.
            // Retain Unity's long-frame cap so background stalls do not inflate the total.
            float realDeltaTime = Mathf.Min(Time.unscaledDeltaTime, Time.maximumDeltaTime);
            _saveManager.TickPlayTime(realDeltaTime, ShouldAdvancePlayTime(currentState));
#if PAL3
            // Native underwater updates before script commands can enable or
            // disable it, preserving the newly enabled frame's retained UV.
            if (!_gameTimeProvider.IsPaused && currentState is GameState.Gameplay or GameState.Cutscene)
                _postProcessManager.Update(_gameTimeProvider.DeltaTime);
#endif
            if (currentState != GameState.VideoPlaying &&
                currentState != GameState.Combat)
            {
                try
                {
                    _scriptManager.Update(_gameTimeProvider.DeltaTime);
                }
                catch (Exception exception)
                {
                    if (!_saveManager.TryRecoverFromSceneInitializationFailure(exception))
                        throw;
                    return;
                }

                currentState = _gameStateManager.GetCurrentState();
                if (currentState is not (GameState.Combat or GameState.VideoPlaying) && !_mainMenu.IsServiceMenuOpen)
                    _dialogueManager.Update(_gameTimeProvider.DeltaTime);
            }

            if (currentState == GameState.Combat)
            {
                _battleManager.Update(deltaTime, realDeltaTime);
            }
            else if (currentState == GameState.Gameplay)
            {
                _battleManager.WarmEnvironmentTextures();
            }
            _gamepadFeedback.ProcessBattle(_battleManager.Session);

#if PAL3A
            TickScriptObjectMovements();
#endif
            _battleCoordinator.UpdateEncounterRecovery();
            _playerGamePlayManager.Update(_gameTimeProvider.DeltaTime);
#if PAL3
            TickScriptObjectMovements();
#endif
#if PAL3
            _sceneChallenges.Update(_gameTimeProvider.DeltaTime);
            _sailingMiniGame.Update(_gameTimeProvider.DeltaTime);
#endif
            _informationManager.Update(deltaTime);
            // Covered frames should reset the adaptive sampling window without raising the quality tier.
            _renderingSettingsManager.Update(_sceneManager.IsCameraSuspendedByMenu ? 0f : Time.unscaledDeltaTime);
            _touchControlUIManager.Update();
        }

#if PAL3
        private TextMeshProUGUI CreateSceneChallengeHud()
        {
            var text = Instantiate(debugInfo, debugInfo.transform.parent);
            text.name = "Scene challenge status";
            text.text = string.Empty;
            text.font = menuFont;
            text.fontSize = 24;
            text.color = Color.white;
            text.raycastTarget = false;
            text.alignment = TextAlignmentOptions.Center;
            text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(.5f, 1);
            text.rectTransform.pivot = new Vector2(.5f, 1);
            text.rectTransform.anchoredPosition = new Vector2(0, -24);
            text.rectTransform.sizeDelta = new Vector2(600, 48);
            text.enabled = false;
            return text;
        }
#endif

        private void TickScriptObjectMovements()
        {
            if (!_gameTimeProvider.IsPaused &&
                _gameStateManager.GetCurrentState() is GameState.Gameplay or GameState.Cutscene)
                _sceneManager.GetCurrentScene()?.TickScriptObjectMovements(_gameTimeProvider.DeltaTime);
        }

        private bool ShouldAdvancePlayTime(GameState currentState)
        {
            return PlayTimeTracker.ShouldCount(
                currentState,
                isDebugging: _gameStateManager.IsDebugging,
                hasActiveScene: _sceneManager.GetCurrentScene() != null,
                isInInitView: _mainMenu?.IsInInitView == true,
                isMainMenuOpen: _mainMenu?.IsOpen == true || _mainMenu?.IsServiceMenuOpen == true,
                isWorldMapVisible: _worldMapManager?.IsVisible() == true,
                isRestoring: _saveManager.IsRestoring,
                hasActiveMiniGame: _miniGameHost?.Current != null,
                isWorldClockPaused: _gameTimeProvider.IsPaused);
        }

#if PAL3
        private void OnGUI()
        {
            _playerGamePlayManager?.DrawFieldMonsterCounts();
        }
#endif

        /// <summary>
        /// Main game late update loop.
        /// </summary>
        private void LateUpdate()
        {
            _minimapManager?.RefreshObjectOwnership();
#if PAL3
            _sceneChallenges?.LateUpdate();
            _sailingMiniGame?.LateUpdate();
#endif
            if (_gameTimeProvider.IsPaused)
            {
                if (_fieldHitBody is not null)
                    ClearFieldDamage();
                _wasCameraSuspendedByPause = true;
                _cursorManager?.Update(_playerGamePlayManager, allowHover: false);
                return;
            }

            float deltaTime = _gameTimeProvider.DeltaTime;

            GameState currentState = _gameStateManager.GetCurrentState();
            if (currentState != GameState.VideoPlaying &&
                currentState != GameState.Combat)
            {
                if (_wasCameraSuspendedByPause)
                {
                    _wasCameraSuspendedByPause = false;
                    if (currentState == GameState.Gameplay)
                    {
                        _cameraManager.SynchronizeAfterGameplayResume();
                    }
                }

                _cameraManager.LateUpdate(deltaTime);
                // Sample after movement and camera updates, once per game frame.
                if (_sceneManager.GetCurrentScene() is { DetailLayer: { isActiveAndEnabled: true } details } scene)
                {
                    int leader = _playerActorManager.GetPlayerActorId();
                    details.UpdatePlantTrails(scene, mainCamera, leader, deltaTime);
                    details.Snow?.Advance(scene, leader, deltaTime);
                }
                _minimapManager.LateUpdate(deltaTime);
            }
            UpdateFieldDamage(currentState, deltaTime);
            _cursorManager?.Update(_playerGamePlayManager, allowHover: Application.isFocused);
#if PAL3A
            _skyboxEffects.Update(deltaTime);
            if (currentState == GameState.Gameplay && _sceneManager.GetCurrentScene() != null)
                _taskManager.CapturePendingPictures(mainCamera);
#endif
        }

        private void OnGameSettingsChanged(string settingName)
        {
            if (settingName == nameof(GameSettings.GameSpeed))
            {
                Time.timeScale = _gameSettings.GameSpeed;
            }

            if (settingName == nameof(GameSettings.GamepadVibration) && !_gameSettings.GamepadVibration)
            {
                _gamepadFeedback?.Disable();
            }

            // Broadcast the setting change notification.
            Execute(new SettingChangedNotification(settingName));
        }

        /// <summary>
        /// Execute a command synchronously.
        /// </summary>
        /// <param name="command"></param>
        public void Execute(ICommand command)
        {
#if PAL3A
            if (command is ResetGameStateCommand or GameSwitchToMainMenuCommand)
                _battleManager?.InvalidateTitleProgress();
            if (_miniGameHost?.TryExecuteNativeGhostFrameCommand(command) == true)
                return;
#endif
            // Preprocess the command
#if PAL3A
            _commandPreprocessor.Process(command, CommandPlayerActorId());
#elif PAL3
            _commandPreprocessor.Process(command, _playerActorManager.GetPlayerActorId());
#endif

            // Dispatch and execute the command
            bool success = _commandDispatcher.TryDispatchAndExecute(command);

            if (success && command is CameraShakeEffectCommand shake && shake.Duration > 0 && shake.Amplitude > 0)
            {
                _gamepadFeedback?.Shake(shake.Duration);
            }
            else if (command is ActiveInputDeviceChangedNotification device)
            {
                _gamepadFeedback?.SelectDevice(device.Device);
            }

            // Keep a diagnostic for commands whose executor failed to register.
            if (!success && Attribute.GetCustomAttribute(command.GetType(), typeof(SceCommandAttribute)) != null)
            {
                EngineLogger.LogWarning($"No command executor found for sce command: {command.GetType().Name}");
            }
        }

        private void OnLeaderSelected(int previous, int current)
        {
            // Loading binds the saved leader after restoring the archive's poison timer.
            if (_saveManager?.IsRestoring != true)
                _playerProgressManager.TransferFieldPoison(previous, current);
        }

        private void RefreshSceneWeapon(int actorId)
        {
            var scene = _sceneManager.GetCurrentScene();
            if (scene == null)
                return;

            // A story stand-in can be performing a looping weapon pose
            // while the party member who owns the equipment is hidden.
            foreach (var actor in scene.GetAllActors().Values)
            {
                if (actor.WeaponActorId == actorId)
                    scene.GetActorGameEntity(actor.Id)?.GetComponent<VertexAnimationActorActionController>()?.RefreshWeapon();
            }
        }

        private void OnLowMemory()
        {
            _renderingSettingsManager?.Upscaling.TrimMetalFXContexts();
            _mainMenu?.ReleaseInactiveThumbnails();
            _waterReflectionController?.HandleLowMemory();
            _battleManager?.ReleaseScenePreloads();
            Scene.Details.ScenePackStore.TrimCurrent();
            _gameResourceProvider?.ReleaseReloadableCaches();
            _sceneManager?.RequestMemoryPressureCollection();
        }

        private void OnDisable()
        {
            ClearFieldDamage();
            Application.lowMemory -= OnLowMemory;
            DebugLogConsole.RemoveCommand("info");
            DebugLogConsole.RemoveCommand("Script.Trace");
            _gamepadFeedback?.Dispose();
            _gamepadFeedback = null;
            _wasCameraSuspendedByPause = false;
#if PAL3A
            _battleManager?.InvalidateTitleProgress();
#endif
            if (_gameTimeProvider != null)
                _gameTimeProvider.PauseRequested = null;
            try
            {
                if (_playerProgressManager != null)
                    _playerProgressManager.WeaponChanged -= RefreshSceneWeapon;
                if (_playerActorManager != null)
                    _playerActorManager.LeaderSelected -= OnLeaderSelected;
                if (_toonCameraLighting != null)
                    _toonCameraLighting.Detach();
                if (_waterReflectionController != null)
                {
                    _waterReflectionController.Detach();
                    _waterReflectionController = null;
                }
                if (_gameSettings != null)
                {
                    _gameSettings.OnGameSettingsChanged -= OnGameSettingsChanged;
                    Time.timeScale = 1f;
                }

                var console = DebugLogManager.Instance;
                if (console != null)
                {
                    console.OnLogWindowShown -= OnDebugWindowShown;
                    console.OnLogWindowHidden -= OnDebugWindowHidden;
                }

                // Pending validation still needs the scene and resource services.
                _saveManager?.FlushAutoSave();

                // Initialization can fail before the normal service snapshot is created.
                IDisposable[] services = _allDisposableServices ??
                    FindAnyObjectByType<ServiceLocator>(FindObjectsInactive.Include)?.GetAllRegisteredServices()
                        .OfType<IDisposable>().Distinct().ToArray() ?? Array.Empty<IDisposable>();
                // Detach consumers before tearing down the input actions and resources they use.
                for (int i = services.Length - 1; i >= 0; i--)
                {
                    IDisposable service = services[i];
                    try
                    {
                        EngineLogger.Log($"Disposing service: [{service.GetType().Name}]");
                        service.Dispose();
                    }
                    catch (Exception exception)
                    {
                        Debug.LogException(exception);
                    }
                }
            }
            finally
            {
                // Pipeline overrides must be restored even if another cleanup step fails.
                _renderingSettingsManager?.Dispose();
            }

            EngineLogger.Log("Game exited");
        }

        private void OnDebugWindowShown()
        {
            _gameStateManager.EnterDebugState();
        }

        private void OnDebugWindowHidden()
        {
            _gameStateManager.LeaveDebugState();
            // We need to do this since InGameDebugConsole will reset
            // it's button navigation when it's hidden (not sure why tho).
            DisableInGameDebugConsoleButtonNavigation();
        }

        // Disable button navigation for InGameDebugConsole
        private void DisableInGameDebugConsoleButtonNavigation()
        {
            foreach (Button button in DebugLogManager.Instance.gameObject.GetComponentsInChildren<Button>())
            {
                button.navigation = new Navigation()
                {
                    mode = Navigation.Mode.None
                };
            }
        }

        private void PrintCurrentGameInfo()
        {
            if (_sceneManager.GetCurrentScene() is not { } currentScene)
                return;

            StringBuilder info = new();

            ScnSceneInfo currentSceneInfo = currentScene.GetSceneInfo();

            info.Append($"----- Scene info -----\n" +
                        $"{currentSceneInfo.ToString()}\n");

            ActorMovementController playerActorMovementController = currentScene
                .GetActorGameEntity(_playerActorManager.GetPlayerActorId()).GetComponent<ActorMovementController>();

            info.Append($"----- Player info -----\n" +
                        $"Nav layer: {playerActorMovementController.GetCurrentLayerIndex()}\n" +
                        $"Tile position: {playerActorMovementController.GetTilePosition()}\n");

            info.Append("----- Team info -----\n" +
                        $"Actors in team: {string.Join(", ", _teamManager.GetActorsInTeam().Select(_ => _.ToString()))}\n");

            info.Append(_userVariableManager.Aggregate("----- Variables info -----\n",
                    (current, variable) => current + $"{variable.Key}: {variable.Value}\n"));

            info.Append(_inventoryManager);

            EngineLogger.Log(info.ToString() + '\n');
        }
    }
}
