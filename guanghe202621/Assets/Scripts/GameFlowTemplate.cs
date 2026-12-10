using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif

/// <summary>接入美术可编辑的 UI 预置体，负责菜单、暂停、结果与对话的显示和按钮事件。</summary>
[DefaultExecutionOrder(-200)]
public sealed class GameFlowTemplate : MonoBehaviour
{
    [Header("只接入本场景 Canvas 下的 UI 预置体实例")]
    [Tooltip("可拖入 Hierarchy 中的主菜单。留空时根据 GameUIPanel 自动接入；运行时显示实际使用的实例。")]
    [SerializeField, InspectorName("场景中的主菜单")] private GameObject mainMenuPrefab;
    [Tooltip("可拖入 Hierarchy 中的暂停面板。替换实例后会重新识别面板类型。")]
    [SerializeField, InspectorName("场景中的暂停面板")] private GameObject pausePanelPrefab;
    [Tooltip("可拖入 Hierarchy 中的 HudPanel，开始游戏后显示的就是这份场景实例。")]
    [SerializeField, InspectorName("场景中的游戏界面")] private GameObject hudPanelPrefab;
    [SerializeField, InspectorName("开场教学暂时隐藏的 HUD 控件")] private GameObject[] openingHudControls;
    public void SetOpeningHudVisible(bool visible) => SetOpeningHudVisible(visible, visible);
    public void SetOpeningHudVisible(bool visible, bool pauseMenuVisible)
    {
        if (openingHudControls != null)
            foreach (var item in openingHudControls)
            {
                bool show = item == pauseMenuButton ? pauseMenuVisible : visible;
                if (item && item.activeSelf != show) item.SetActive(show);
            }
        SetPauseMenuVisible(pauseMenuVisible);
    }

    internal void SetPauseMenuVisible(bool pauseMenuVisible)
    {
        if (pauseMenuButton && pauseMenuButton.activeSelf != pauseMenuVisible)
            pauseMenuButton.SetActive(pauseMenuVisible);
    }
    [Header("关卡加载（可选）")]
    [Tooltip("留空时在当前场景开始游戏；填写后加载指定关卡。指定场景需要加入构建场景列表。")]
    [SerializeField, InspectorName("游戏关卡场景名")] private string gameplaySceneName = "";
    [SerializeField, InspectorName("主菜单中冻结当前关卡")]
    private bool freezeGameplayInMainMenu;
#if UNITY_EDITOR
    [SerializeField, InspectorName("Play Mode 从村庄出生点测试")] private bool startAtVillageForPlaytest;
#endif

    public int LastUiInteractionFrame { get; private set; } = -1;
    public bool HasOpenGameplayModal => GameSaving.SaveGamePanel.AnyOpen || IsVisible(dialoguePanel) || IsVisible(mainConfirmationPanel) ||
        IsVisible(pauseConfirmationPanel) || IsVisible(hudConfirmationPanel) ||
        IsVisible(settingsPanel) || IsVisible(pauseSettingsPanel) || IsVisible(helpPanel) ||
        IsVisible(pauseHelpPanel) || IsVisible(versionPanel);

    private GameObject mainMenu;
    private GameSaving.SaveGamePanel departureSavePanel;
    private GameObject pausePanel;
    private GameObject hudPanel;
    internal GameObject GameplayHud => hudPanel;
    private GameObject pauseMenuButton;
    private GameObject mainConfirmationPanel;
    private GameObject pauseConfirmationPanel;
    private GameObject hudConfirmationPanel;
    private GameObject settingsPanel;
    private GameObject pauseSettingsPanel;
    private GameObject helpPanel;
    private GameObject pauseHelpPanel;
    private GameObject versionPanel;
    private GameObject dialoguePanel;
    private GameObject resultPanel;
    private Text dialogueTitle;
    private Text dialogueSpeaker;
    private Text dialogueContent;
    private Text resultTitle;
    private AudioManager audioManager;
    private SceneTransitionManager transitions;
    private Camera menuCamera;
    private AudioListener menuListener;
    private Scene menuScene;
    private Action confirmAction;
    private bool levelLoaded;
    private bool restartingGame;
    // Unity 重载脚本时保存 UI 状态，但运行时事件必须重新绑定。
    [SerializeField, HideInInspector] private GameState uiState = GameState.MainMenu;
    [NonSerialized] private bool callbacksBound;
    [NonSerialized] private List<Action> releaseBindings = new List<Action>();

    private void Awake() => InitializeUi(false);

    private void Start()
    {
        if (!callbacksBound && !InitializeUi(true)) return;
        // 所有场景物体完成 Awake 后，再确保编辑时隐藏的 UI Canvas 已打开。
        if (mainMenu != null) ActivateUiCanvas(mainMenu);
        if (pausePanel != null) ActivateUiCanvas(pausePanel);
        if (hudPanel != null) ActivateUiCanvas(hudPanel);
        // 打开父 Canvas 时，场景中保存的暂停预览也可能一起激活，按游戏状态重新整理显示。
        RestoreVisibleState();
    }

    private void OnEnable()
    {
        // Awake 不会在运行中编译后再次调用，OnEnable 会，因此在这里恢复事件。
        if (!callbacksBound) InitializeUi(true);
    }

    private bool InitializeUi(bool restoreState)
    {
        GameSaving.GameSaveManager.EnsureCreated();
        if (callbacksBound) return true;
        releaseBindings ??= new List<Action>();
        menuScene = gameObject.scene;
        menuCamera = GetComponent<Camera>();
        menuListener = GetComponent<AudioListener>();
        audioManager = GetComponent<AudioManager>() ?? gameObject.AddComponent<AudioManager>();
        audioManager.Initialize();
        if (transitions == null) transitions = SceneTransitionManager.Create();
        EnsureEventSystem();

        mainMenu = ResolveUiPanel(mainMenuPrefab, GameUIPanel.PanelKind.MainMenu, "MainMenu", "MainMenuPanel");
        pausePanel = ResolveUiPanel(pausePanelPrefab, GameUIPanel.PanelKind.PausePanel, "PausePanel", "PausePanel");
        hudPanel = ResolveUiPanel(hudPanelPrefab, GameUIPanel.PanelKind.HudPanel, "HudPanel", "GameplayHUD");
        if (mainMenu == null || pausePanel == null || hudPanel == null)
        {
            // 配置暂时缺失时保留组件启用状态，修正引用后仍可重新接入。
            return false;
        }

        // Inspector 在运行时直接显示当前使用的场景对象，方便确认美术改的是哪一份。
        mainMenuPrefab = mainMenu;
        pausePanelPrefab = pausePanel;
        hudPanelPrefab = hudPanel;
        // 正式关卡允许在编辑时隐藏 GameUI；运行时打开已有 Canvas，不另建界面。
        ActivateUiCanvas(mainMenu);
        ActivateUiCanvas(pausePanel);
        ActivateUiCanvas(hudPanel);
        FixCollapsedUiLayout(mainMenu);
        FixCollapsedUiLayout(pausePanel);
        FixCollapsedUiLayout(hudPanel);
        pauseMenuButton = FindObject(hudPanel, "PauseButton");
        mainConfirmationPanel = FindObject(mainMenu, "ConfirmationPanel");
        pauseConfirmationPanel = FindObject(pausePanel, "ConfirmationPanel");
        hudConfirmationPanel = FindObject(hudPanel, "ConfirmationPanel");
        settingsPanel = FindObject(mainMenu, "SettingsPanel");
        pauseSettingsPanel = FindObject(pausePanel, "SettingsPanel");
        helpPanel = FindObject(mainMenu, "HelpPanel");
        pauseHelpPanel = FindObject(pausePanel, "HelpPanel");
        versionPanel = FindObject(mainMenu, "VersionPanel");
        dialoguePanel = FindObject(hudPanel, "DialoguePanel");
        resultPanel = FindObject(hudPanel, "ResultPanel");
        dialogueTitle = FindComponent<Text>(dialoguePanel, "Title");
        dialogueSpeaker = FindComponent<Text>(dialoguePanel, "SpeakerText");
        dialogueContent = FindComponent<Text>(dialoguePanel, "DialogueText");
        DialogueFontUtility.ApplyFallback(dialogueTitle);
        DialogueFontUtility.ApplyFallback(dialogueSpeaker);
        DialogueFontUtility.ApplyFallback(dialogueContent);
        resultTitle = FindComponent<Text>(resultPanel, "ResultTitle");

        BindButtons();
        if (FindComponent<Button>(mainMenu, "StartButton") == null)
            Debug.LogError("主菜单缺少开始按钮的功能引用。请在 GameUIPanel 中把“开始游戏按钮”关联到实际 Button。", mainMenu);
        BindSettings();
        GameEventCenter.DialogueRequested -= OnDialogueRequested;
        GameEventCenter.DialogueRequested += OnDialogueRequested;
        callbacksBound = true;
        if (restoreState) RestoreVisibleState();
        else ShowMainMenu();
        return true;
    }

    private void OnDisable() => ReleaseBindings();

    private void OnDestroy()
    {
        ReleaseBindings();
        if (GameStateManager.Current == GameState.Paused) Time.timeScale = 1f;
    }

    private void ReleaseBindings()
    {
        GameEventCenter.DialogueRequested -= OnDialogueRequested;
        if (releaseBindings != null)
        {
            foreach (Action release in releaseBindings) release();
            releaseBindings.Clear();
        }
        callbacksBound = false;
    }

    private void RestoreVisibleState()
    {
        mainMenu.SetActive(uiState == GameState.MainMenu);
        hudPanel.SetActive(uiState != GameState.MainMenu);
        pausePanel.SetActive(uiState == GameState.Paused);
        GameStateManager.SetState(uiState);
        Time.timeScale = uiState == GameState.Paused || (uiState == GameState.MainMenu && freezeGameplayInMainMenu) ? 0f : 1f;
        // 确认操作的委托无法跨脚本重载保存，取消旧确认框，避免出现空确认按钮。
        if (confirmAction == null) CloseConfirmation();
        Canvas.ForceUpdateCanvases();
    }

    private void ChangeState(GameState next)
    {
        uiState = next;
        GameStateManager.SetState(next);
    }

    private void Update()
    {
        // Ending input is handled by the presentation, including Escape.
        if (GamePresentation.PresentationRuntime.Instance && GamePresentation.PresentationRuntime.Instance.Director.IsEnding) return;
        if (!PausePressed()) return;
        if (GameStateManager.Current == GameState.Playing && StoryOwnsInput()) return;
        LastUiInteractionFrame = Time.frameCount;
        if (GameSaving.SaveGamePanel.TryCloseTop()) return;
        if (IsActive(dialoguePanel)) dialoguePanel.SetActive(false);
        else if (IsAnyConfirmationOpen()) CloseConfirmation();
        else if (IsActive(settingsPanel) || IsActive(pauseSettingsPanel)) { ShowPanel(settingsPanel, false); ShowPanel(pauseSettingsPanel, false); }
        else if (IsActive(helpPanel) || IsActive(pauseHelpPanel)) { ShowPanel(helpPanel, false); ShowPanel(pauseHelpPanel, false); }
        else if (IsActive(versionPanel)) versionPanel.SetActive(false);
        else if (GameStateManager.Current == GameState.Playing) PauseGame();
        else if (GameStateManager.Current == GameState.Paused) ResumeGame();
    }

    private GameObject ResolveUiPanel(GameObject panel, GameUIPanel.PanelKind kind,
        string instanceName, string legacyName)
    {
        // 只从当前场景 Canvas 中选择，包括未激活的游戏和暂停面板。
        var views = FindObjectsByType<GameUIPanel>(FindObjectsInactive.Include);
        GameObject scenePanel = null;
        foreach (var view in views)
        {
            if (view.Kind != kind || !IsCanvasInstance(view.gameObject)) continue;
            // 同类型重复拖入时，优先使用后放到 Canvas 下的实例，避免旧引用压过新面板。
            if (scenePanel == null || view.transform.GetSiblingIndex() > scenePanel.transform.GetSiblingIndex())
                scenePanel = view.gameObject;
        }
        if (scenePanel == null && IsCanvasInstance(panel))
            scenePanel = panel;

        // 兼容未挂 GameUIPanel 的旧场景。新预置体改名后由类型识别。
        if (scenePanel == null)
        {
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                foreach (Transform item in root.GetComponentsInChildren<Transform>(true))
                {
                    if (item.name != instanceName && item.name != legacyName) continue;
                    if (!IsCanvasInstance(item.gameObject)) continue;
                    scenePanel = item.gameObject;
                    break;
                }
                if (scenePanel != null) break;
            }
        }

        if (scenePanel != null)
        {
            foreach (var view in views)
            {
                if (view.Kind != kind || !IsCanvasInstance(view.gameObject) || view.gameObject == scenePanel) continue;
                view.gameObject.SetActive(false);
                Debug.LogWarning($"场景中有重复的{instanceName}，已使用“{scenePanel.name}”并关闭另一份。请在编辑器里保留一份面板。", this);
            }
            return scenePanel;
        }

        Debug.LogError($"Canvas 下缺少{instanceName}实例。请把你编辑的预置体拖入 Canvas，保留根节点的 GameUIPanel 组件。", this);
        return null;
    }

    private bool IsCanvasInstance(GameObject panel)
    {
        return panel != null && panel.scene == gameObject.scene && panel.transform.parent != null &&
            panel.transform.parent.GetComponentInParent<Canvas>(true) != null;
    }
    private static void EnsureEventSystem()
    {
        if (FindAnyObjectByType<EventSystem>() != null) return;
        var eventSystem = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
        eventSystem.AddComponent<InputSystemUIInputModule>();
#else
        eventSystem.AddComponent<StandaloneInputModule>();
#endif
    }
    private void BindButtons()
    {
        var startMenuController = mainMenu.GetComponent<StartMenuController>();
        Bind(mainMenu, "StartButton", () =>
        {
            bool offerSaves = true;
#if UNITY_EDITOR
            offerSaves = !startAtVillageForPlaytest;
#endif
            if (offerSaves && GameSaving.GameSaveManager.Instance is { } saves && saves.HasPlayableSave())
            {
                OpenDepartureSavePanel();
                return;
            }
            audioManager.PlayUiClick();
            PlayNewGameFromMenu();
        }, playClick: false);
        Bind(mainMenu, "SettingsButton", () => ShowPanel(settingsPanel));
        Bind(mainMenu, "HelpButton", () => ShowAnimatedPanel(helpPanel, "caozuo"));
        Bind(mainMenu, "VersionButton", () => ShowPanel(versionPanel));
        Bind(mainMenu, "ExitButton", () =>
        {
            if (startMenuController != null) startMenuController.PlayExitThen(ExitGame);
            else ExitGame();
        });
        pausePanel.GetComponentInChildren<GameSaving.SaveGameMenuEntry>(true)?.BindNewJourney(StartNewJourneyFromPause);
        Bind(pausePanel, "ResumeButton", ResumeGame);
        Bind(pausePanel, "PauseSettingsButton", () => ShowPanel(pauseSettingsPanel));
        Bind(pausePanel, "PauseHelpButton", () => ShowAnimatedPanel(pauseHelpPanel, "caozuo"));
        Bind(pausePanel, "ResetButton", () => Confirm(pauseConfirmationPanel, ConfirmationDialog.Kind.ResetLevel, ResumeAndReturnToCheckpoint));
        Bind(pausePanel, "ReturnToMenuButton", () => Confirm(pauseConfirmationPanel, ConfirmationDialog.Kind.ReturnToMenu, ReturnToMainMenu));

        Bind(hudPanel, "PauseButton", PauseGame);
        // Both menu buttons reset movable blocks and return the player to the checkpoint.
        Bind(hudPanel, "ResetButton", ReturnPlayerToCheckpoint);

        Bind(mainConfirmationPanel, "ConfirmButton", ConfirmAction);
        Bind(mainConfirmationPanel, "CancelButton", CloseConfirmation);
        Bind(pauseConfirmationPanel, "ConfirmButton", ConfirmAction);
        Bind(pauseConfirmationPanel, "CancelButton", CloseConfirmation);
        Bind(hudConfirmationPanel, "ConfirmButton", ConfirmAction);
        Bind(hudConfirmationPanel, "CancelButton", CloseConfirmation);
        Bind(settingsPanel, "CloseButton", () => ShowPanel(settingsPanel, false));
        Bind(pauseSettingsPanel, "CloseButton", () => ShowPanel(pauseSettingsPanel, false));
        Bind(helpPanel, "CloseButton", () => ShowPanel(helpPanel, false));
        Bind(pauseHelpPanel, "CloseButton", () => ShowPanel(pauseHelpPanel, false));
        Bind(versionPanel, "CloseButton", () => ShowPanel(versionPanel, false));
        Bind(dialoguePanel, "DialogueContinueButton", () => ShowPanel(dialoguePanel, false));
        Bind(resultPanel, "RetryButton", () => { ShowPanel(resultPanel, false); ResetLevel(); });
        Bind(resultPanel, "ResultMenuButton", () => Confirm(hudConfirmationPanel, ConfirmationDialog.Kind.ReturnToMenu, ReturnToMainMenu));
    }

    private void PlayNewGameFromMenu()
    {
        if (GameStateManager.Current != GameState.MainMenu || GameSaving.GameSaveManager.IsLoading) return;
        var animation = mainMenu.GetComponent<StartMenuController>();
        if (animation != null) animation.PlayStartThen(StartGame);
        else StartGame();
    }

    private void OpenDepartureSavePanel()
    {
        var entry = mainMenu.GetComponentInChildren<GameSaving.SaveGameMenuEntry>(true);
        if (entry && entry.TryOpen(PlayNewGameFromMenu)) return;
        if (!departureSavePanel)
        {
            var prefab = Resources.Load<GameSaving.SaveGamePanel>("UI/SaveGamePanel");
            if (!prefab)
            {
                Debug.LogError("出发按钮无法打开存档面板。", this);
                return;
            }
            departureSavePanel = Instantiate(prefab, mainMenu.transform, false);
        }
        departureSavePanel.Show(false, PlayNewGameFromMenu);
    }

    private void BindSettings()
    {
        if (audioManager == null) return;
        BindVolumeSliders(settingsPanel);
        // 暂停音量直接放在书本顶部，从暂停根查找，移动控件后仍沿用原音频回调。
        BindVolumeSliders(pausePanel);
    }

    private void BindVolumeSliders(GameObject panel)
    {
        var music = FindComponent<Slider>(panel, "MusicVolumeSlider");
        var sfx = FindComponent<Slider>(panel, "SfxVolumeSlider");
        if (music != null)
        {
            music.SetValueWithoutNotify(audioManager.MusicVolume);
            music.onValueChanged.AddListener(audioManager.SetMusicVolume);
            BindVolumeFeedback(music);
            releaseBindings.Add(() => { if (music != null) music.onValueChanged.RemoveListener(audioManager.SetMusicVolume); });
        }
        if (sfx != null)
        {
            sfx.SetValueWithoutNotify(audioManager.SfxVolume);
            sfx.onValueChanged.AddListener(audioManager.SetSfxVolume);
            BindVolumeFeedback(sfx);
            releaseBindings.Add(() => { if (sfx != null) sfx.onValueChanged.RemoveListener(audioManager.SetSfxVolume); });
        }
    }

    private void BindVolumeFeedback(Slider slider)
    {
        var feedback = slider.GetComponent<VolumeSliderFeedback>();
        if (!feedback) feedback = slider.gameObject.AddComponent<VolumeSliderFeedback>();
        feedback.Bind(audioManager);
        releaseBindings.Add(() => { if (feedback) feedback.Bind(null); });
    }

    public void StartGame()
    {
        if (!callbacksBound && !InitializeUi(true)) return;
        if (!string.IsNullOrWhiteSpace(gameplaySceneName) && gameplaySceneName != menuScene.name)
        {
            // 场景名误填为项目名等情况，仍然进入当前 Canvas 的游戏界面。
            if (!Application.CanStreamedLevelBeLoaded(gameplaySceneName))
            {
                Debug.LogWarning($"关卡“{gameplaySceneName}”不存在或未加入构建列表，已进入当前场景的游戏界面。制作 UI 时请把“游戏关卡场景名”留空。", this);
                EnterGame();
                return;
            }
            transitions.LoadLevelAdditive(gameplaySceneName, () =>
            {
                levelLoaded = true;
                SceneManager.SetActiveScene(SceneManager.GetSceneByName(gameplaySceneName));
                SetMenuCamera(false);
                EnterGame();
            });
        }
        else EnterGame();
    }

    private void EnterGame()
    {
        HideOptionalPanels();
        FixCollapsedUiLayout(hudPanel);
        hudPanel.SetActive(true);
        mainMenu.SetActive(false);
        pausePanel.SetActive(false);
        Time.timeScale = 1f;
        Canvas.ForceUpdateCanvases();
#if UNITY_EDITOR
        if (startAtVillageForPlaytest && !GameSaving.GameSaveManager.IsLoading) PrepareVillagePlaytest();
#endif
        ChangeState(GameState.Playing);
        audioManager.PlayGameplayMusic();
    }

#if UNITY_EDITOR
    private void PrepareVillagePlaytest()
    {
        var runtime = GamePresentation.PresentationRuntime.Instance;
        var scene = runtime ? runtime.Scene : null;
        if (!scene || !scene.player || scene.checkpoints == null || scene.checkpoints.Length == 0 || !scene.checkpoints[0])
            return;

        var spawn = scene.checkpoints[0];
        GameSaving.GameSaveManager.UseVillagePlaytestSaves();
        scene.initialEpisode = string.Empty;
        foreach (var root in scene.gameObject.scene.GetRootGameObjects())
            foreach (var opening in root.GetComponentsInChildren<LevelKit.PlayerOpeningSequence>(true))
                opening.CompleteForSaveLoad();

        Vector2 position = spawn.Position + Vector2.up * .02f;
        scene.player.RestoreSave(new GameSaving.PlayerSaveData
        {
            position = position, returnPosition = position, facing = -1, checkpoint = "village.spawn"
        }, _ => spawn.gameObject);
    }
#endif

    private static void ActivateUiCanvas(GameObject panel)
    {
        // 隐藏的嵌套 Canvas 的 rootCanvas 可能指向自身，因此逐级打开实际父 Canvas。
        for (Transform item = panel.transform; item != null; item = item.parent)
            if (item.TryGetComponent<Canvas>(out var canvas))
            {
                item.gameObject.SetActive(true);
                canvas.enabled = true;
            }
    }

    private static void FixCollapsedUiLayout(GameObject panel)
    {
        if (panel.transform is not RectTransform rect || rect.parent is not RectTransform) return;

        if (rect.localScale.x == 0f || rect.localScale.y == 0f)
            rect.localScale = Vector3.one;

        // 修复旧场景中被压成零宽高的根面板，正常的美术布局保持原值。
        bool widthCollapsed = rect.anchorMin.x == rect.anchorMax.x && rect.sizeDelta.x <= 0f;
        bool heightCollapsed = rect.anchorMin.y == rect.anchorMax.y && rect.sizeDelta.y <= 0f;
        if (!widthCollapsed && !heightCollapsed) return;

        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static bool StoryOwnsInput()
    {
        var presentation = GamePresentation.PresentationRuntime.Instance;
        var director = presentation ? presentation.Director : null;
        if (director != null && director.ResetOnly) return false;
        if (director != null && (director.Active || director.HasPendingEpisodes || director.CameraBusy)) return true;
        if (LevelKit.MillBattle.PlayingIntroduction) return true;
        var player = ActivePlayer();
        return player && (player.ConversationBlocksInput || LevelKit.PlayerOpeningSequence.BlocksGameplayInput(player));
    }

    private int pauseRequestedFrame = -1;

    public void PauseGame()
    {
        if (GameStateManager.Current == GameState.Playing && !StoryOwnsInput())
            pauseRequestedFrame = Time.frameCount;
    }

    private void LateUpdate()
    {
        // A story can start later in Update, after the menu has read Escape.
        if (pauseRequestedFrame != Time.frameCount || GameStateManager.Current != GameState.Playing || StoryOwnsInput()) return;
        ChangeState(GameState.Paused);
        pausePanel.SetActive(true);
    }

    public void ResumeGame()
    {
        if (GameStateManager.Current != GameState.Paused) return;
        HideOptionalPanels();
        ChangeState(GameState.Playing);
        pausePanel.SetActive(false);
    }

    /// <summary>Replay from a clean scene, rather than carrying completed puzzles into the main menu.</summary>
    public void RestartGameToMainMenu() => RestartScene(false);

    private void StartNewJourneyFromPause()
    {
        if (GameStateManager.Current == GameState.Paused && !GameSaving.GameSaveManager.IsLoading)
            RestartScene(true);
    }

    private void RestartScene(bool startNewJourney)
    {
        if (restartingGame || !menuScene.IsValid() || string.IsNullOrEmpty(menuScene.path)) return;
        GameSaving.GameSaveManager.SaveBeforeLeaving();
        if (startNewJourney && (!TryGetComponent<LevelKit.LevelGameFlow>(out var level) || !level.ReloadForNewJourney())) return;
        restartingGame = true;
        var presentation = GamePresentation.PresentationRuntime.Instance;
        if (presentation)
        {
            presentation.CancelCurrentStory();
            presentation.ResetTutorialProgress();
        }
        ItemUnlockManager.ResetProgress();
        ChangeState(GameState.MainMenu);
        if (startNewJourney) return;
        Time.timeScale = 1f;
        SceneManager.LoadScene(menuScene.path, LoadSceneMode.Single);
    }

    public void ReturnToMainMenu()
    {
        GameSaving.GameSaveManager.SaveBeforeLeaving();
        Action finish = () =>
        {
            levelLoaded = false;
            if (menuScene.IsValid() && menuScene.isLoaded) SceneManager.SetActiveScene(menuScene);
            SetMenuCamera(true);
            ShowMainMenu();
        };
        if (levelLoaded) transitions.UnloadLevelAdditive(gameplaySceneName, finish);
        else finish();
    }

    private void ShowMainMenu()
    {
        ChangeState(GameState.MainMenu);
        Time.timeScale = freezeGameplayInMainMenu ? 0f : 1f;
        mainMenu.SetActive(true);
        hudPanel.SetActive(false);
        pausePanel.SetActive(false);
        HideOptionalPanels();
        audioManager.PlayMenuMusic();
    }

    private void ResumeAndReturnToCheckpoint()
    {
        ResumeGame();
        StartCoroutine(ReturnAfterResume());
    }

    private System.Collections.IEnumerator ReturnAfterResume()
    {
        // LevelGameFlow suppresses gameplay input for the entire state-change frame.
        yield return null;
        if (GameStateManager.Current == GameState.Playing) ReturnPlayerToCheckpoint();
    }

    private void ReturnPlayerToCheckpoint()
    {
        ActivePlayer()?.TryReturnToCheckpoint(fromUi: true, resetBlocks: true);
    }

    private static LevelKit.PlayerActionController ActivePlayer()
    {
        var scene = SceneManager.GetActiveScene();
        foreach (var player in FindObjectsByType<LevelKit.PlayerActionController>(FindObjectsSortMode.None))
        {
            if (player.gameObject.scene != scene) continue;
            return player;
        }
        return null;
    }

    public void ResetLevel()
    {
        Action finish = () =>
        {
            GameEventCenter.PublishLevelReset();
            ChangeState(GameState.Playing);
            pausePanel.SetActive(false);
            ShowPanel(resultPanel, false);
        };
        if (levelLoaded) transitions.ReloadLevelAdditive(gameplaySceneName, finish);
        else finish();
    }

    public void ShowVictory() => ShowResult(true);
    public void ShowDefeat() => ShowResult(false);
    public void ShowDialogue(string speaker, string line) => GameEventCenter.RequestDialogue(speaker, line);
    public void ShowNarration(string line) => ShowDialogue("旁白", line);

    private void ShowResult(bool victory)
    {
        ChangeState(victory ? GameState.Victory : GameState.Defeat);
        if (resultTitle != null) resultTitle.text = victory ? "关卡完成" : "挑战失败";
        ShowPanel(resultPanel);
    }

    private void OnDialogueRequested(string speaker, string line)
    {
        if (dialogueTitle != null)
            dialogueTitle.text = speaker == "旁白" ? "旁白提示" : "对话";

        if (dialogueSpeaker != null)
        {
            dialogueSpeaker.text = speaker ?? string.Empty;
            dialogueSpeaker.gameObject.SetActive(!string.IsNullOrWhiteSpace(speaker));
        }

        if (dialogueContent != null) dialogueContent.text = line ?? string.Empty;
        ShowPanel(dialoguePanel);
        if (dialoguePanel != null) dialoguePanel.transform.SetAsLastSibling();
    }

    private void Confirm(GameObject panel, ConfirmationDialog.Kind kind, Action action)
    {
        if (panel == null) { Debug.LogError("确认弹窗缺失：请在对应 prefab 内添加 ConfirmationPanel。"); return; }
        ShowPanel(panel);
        if (!ConfirmationDialog.TryShow(panel, kind))
        {
            ShowPanel(panel, false);
            Debug.LogError("当前运行中的确认弹窗还是旧实例，缺少对应的文案物体。若刚在运行中更新过预制体，请停止运行后重新开始，让场景使用更新后的预制体；无需手动添加 OnClick。", panel);
            return;
        }
        confirmAction = action;
        panel.transform.SetAsLastSibling();
    }

    private void ConfirmAction() { var action = confirmAction; CloseConfirmation(); action?.Invoke(); }
    private bool IsAnyConfirmationOpen() => IsActive(mainConfirmationPanel) || IsActive(pauseConfirmationPanel) || IsActive(hudConfirmationPanel);

    private void CloseConfirmation()
    {
        if (mainConfirmationPanel != null && mainConfirmationPanel.activeSelf)
            mainMenu?.GetComponent<StartMenuController>()?.CancelPress();

        ShowPanel(mainConfirmationPanel, false);
        ShowPanel(pauseConfirmationPanel, false);
        ShowPanel(hudConfirmationPanel, false);
        confirmAction = null;
    }
    private void HideOptionalPanels()
    {
        CloseConfirmation(); ShowPanel(settingsPanel, false); ShowPanel(pauseSettingsPanel, false); ShowPanel(helpPanel, false); ShowPanel(pauseHelpPanel, false);
        ShowPanel(versionPanel, false); ShowPanel(dialoguePanel, false); ShowPanel(resultPanel, false);
    }
    private static void ShowPanel(GameObject panel, bool visible = true) { if (panel != null) panel.SetActive(visible); }
    private static void ShowAnimatedPanel(GameObject panel, string stateName)
    {
        if (!panel) return;
        ShowPanel(panel);
        Animator animator = panel.GetComponent<Animator>();
        if (!animator || !animator.runtimeAnimatorController || string.IsNullOrEmpty(stateName)) return;
        animator.updateMode = AnimatorUpdateMode.UnscaledTime;
        animator.Rebind();
        animator.Play(stateName, 0, 0f);
        animator.Update(0f);
    }
    private static bool IsActive(GameObject panel) => panel != null && panel.activeSelf;
    private static bool IsVisible(GameObject panel) => panel != null && panel.activeInHierarchy;
    private void SetMenuCamera(bool value) { if (menuCamera != null) menuCamera.enabled = value; if (menuListener != null) menuListener.enabled = value; }

    private void Bind(GameObject root, string buttonName, UnityEngine.Events.UnityAction action, bool playClick = true)
    {
        var button = FindComponent<Button>(root, buttonName);
        if (button == null) return;
        UnityEngine.Events.UnityAction listener = () =>
        {
            LastUiInteractionFrame = Time.frameCount;
            if (playClick && buttonName != "PauseButton" && buttonName != "ResumeButton") audioManager.PlayUiClick();
            action?.Invoke();
        };
        button.onClick.AddListener(listener);
        // 保留关卡的 UI 输入屏蔽，并在重载时只移除本脚本添加的回调。
        releaseBindings.Add(() => { if (button != null) button.onClick.RemoveListener(listener); });
    }

    private static GameObject FindObject(GameObject root, string objectName)
    {
        if (root == null) return null;
        var view = root.GetComponentInParent<GameUIPanel>(true);
        if (view != null)
        {
            GameObject linked = view.FindElement(objectName, root.transform);
            if (linked != null) return linked;
        }
        foreach (var item in root.GetComponentsInChildren<Transform>(true)) if (item.name == objectName) return item.gameObject;
        return null;
    }
    private static T FindComponent<T>(GameObject root, string objectName) where T : Component
    {
        var item = FindObject(root, objectName);
        return item != null ? item.GetComponent<T>() : null;
    }
    private bool PausePressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.Escape);
#endif
    }
    private void ExitGame()
    {
        GameSaving.GameSaveManager.SaveBeforeLeaving();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
