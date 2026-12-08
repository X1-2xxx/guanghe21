using System;
using System.Collections;
using System.IO;
using GamePresentation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GameSaving
{
    /// <summary>全局存档入口：自动槽与三个手动槽互不覆盖，UI 只调用此接口。</summary>
    [DefaultExecutionOrder(-500), DisallowMultipleComponent]
    public sealed class GameSaveManager : MonoBehaviour
    {
        public static GameSaveManager Instance { get; private set; }
        public static bool IsLoading { get; private set; }
        public event Action SlotsChanged;
        public event Action<string> Message;
        [SerializeField, Min(10f), InspectorName("定时自动保存间隔（秒）")] private float automaticInterval = 30f;
        [field: SerializeField, HideInInspector] public double PlaySeconds { get; private set; }
        [field: SerializeField, HideInInspector] public int Chapter { get; private set; } = 1;
        public bool CanSaveNow => sessionActive && !IsLoading && bridge != null && bridge.CanCapture &&
            (GameStateManager.Current == GameState.Playing || GameStateManager.Current == GameState.Paused);
        public string SaveDirectory => store.DirectoryPath;
        [SerializeField, HideInInspector] private bool windmillPlaytestSession;
#if UNITY_EDITOR
        private static bool windmillPlaytest;

        internal static void UseWindmillPlaytestSaves()
        {
            windmillPlaytest = true;
            EnsureCreated();
            Instance.windmillPlaytestSession = true;
            Instance.store = Instance.CreateStore();
            Instance.SlotsChanged?.Invoke();
        }
#endif

        private SaveGameStore store;
        private SaveSceneBridge bridge;
        [SerializeField, HideInInspector] private SaveGameData lastSnapshot;
        [SerializeField, HideInInspector] private bool sessionActive;
        private bool capturePending;
        private float captureAt, nextAutomatic;
        private Coroutine bindingRoutine;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            IsLoading = false;
#if UNITY_EDITOR
            windmillPlaytest = false;
#endif
        }

        private SaveGameStore CreateStore()
        {
#if UNITY_EDITOR
            if (windmillPlaytest || windmillPlaytestSession)
                return new SaveGameStore(Path.Combine(Application.temporaryCachePath, "WindmillPlaytestSaves"));
#endif
            return new SaveGameStore(Path.Combine(Application.persistentDataPath, "StorySaves"));
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap()
        {
            EnsureCreated();
        }
        /// <summary>场景 UI 的备用入口，兼容编辑器在运行中加入存档组件的情况。</summary>
        public static void EnsureCreated()
        { if (!Instance) { Instance = FindAnyObjectByType<GameSaveManager>(); if (!Instance) new GameObject("Game Save Manager").AddComponent<GameSaveManager>(); } }
        private void Awake()
        {
            if (Instance && Instance != this) { Destroy(gameObject); return; }
            Instance = this; DontDestroyOnLoad(gameObject);
            store = CreateStore();
        }
        private void OnEnable()
        {
            // 编辑器运行中重新编译后，接回现有数据管理器与场景，不重复创建。
            if (!Instance) Instance = this;
            store ??= CreateStore();
            SceneManager.sceneLoaded += SceneLoaded;
            GameEventCenter.StateChanged += StateChanged;
            ItemUnlockManager.UnlockStateChanged += ItemChanged;
            PresentationEvents.Observed += Observed;
            PresentationEvents.Signalled += Signalled;
            var currentScene = SceneManager.GetActiveScene();
            if (currentScene.IsValid() && currentScene.isLoaded) SceneLoaded(currentScene, LoadSceneMode.Single);
        }
        private void OnDisable()
        {
            SceneManager.sceneLoaded -= SceneLoaded;
            GameEventCenter.StateChanged -= StateChanged;
            ItemUnlockManager.UnlockStateChanged -= ItemChanged;
            PresentationEvents.Observed -= Observed;
            PresentationEvents.Signalled -= Signalled;
        }
        private void OnDestroy() { if (Instance == this) Instance = null; }
        private void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            bridge = null;
            if (bindingRoutine != null) StopCoroutine(bindingRoutine);
            bindingRoutine = StartCoroutine(BindAfterStart(scene));
        }
        private IEnumerator BindAfterStart(Scene scene)
        {
            // 场景绑定器和拾取物的 Start 完成后再收集；不能只在主菜单中猜测对象。
            yield return null;
            if (scene.IsValid() && scene.isLoaded) bridge = new SaveSceneBridge(scene);
            bindingRoutine = null;
        }
        private void StateChanged(GameState state)
        {
            if (IsLoading) return;
            if (state == GameState.MainMenu) { sessionActive = false; capturePending = false; return; }
            if (state == GameState.Playing && !sessionActive)
            {
                sessionActive = true; PlaySeconds = 0; Chapter = 1; lastSnapshot = null;
                ItemUnlockManager.ResetProgress();
                if (PresentationRuntime.Instance) PresentationRuntime.Instance.ResetTutorialProgress();
                RequestAutomaticSave(); nextAutomatic = Time.unscaledTime + automaticInterval;
            }
        }
        private void Update()
        {
            if (IsLoading || !sessionActive) return;
            if (GameStateManager.Current == GameState.Playing)
            {
                PlaySeconds += Time.unscaledDeltaTime;
                if (Time.unscaledTime >= nextAutomatic) { RequestAutomaticSave(); nextAutomatic = Time.unscaledTime + automaticInterval; }
            }
        }
        private void LateUpdate()
        {
            if (!capturePending || Time.unscaledTime < captureAt || !CanSaveNow) return;
            capturePending = false;
            Write(0);
        }
        public SaveSlotInfo GetSlot(int slot) => store.Read(slot);
        public void RequestAutomaticSave()
        {
            if (IsLoading || !sessionActive) return;
            if (!capturePending) captureAt = Time.unscaledTime + .35f;
            capturePending = true;
        }
        private void ItemChanged(GameItemId item, bool unlocked) { if (unlocked) RequestAutomaticSave(); }
        private void Observed(PlayEvent kind, Component actor, Component subject, float value)
        {
            if (!sessionActive || IsLoading) return;
            if (kind == PlayEvent.CheckpointReached && PresentationRuntime.Instance && PresentationRuntime.Instance.Scene)
            {
                var points = PresentationRuntime.Instance.Scene.checkpoints;
                int index = points == null ? -1 : Array.FindIndex(points, point => point == subject);
                if (index >= 1) Chapter = Math.Max(Chapter, 2);
            }
            if (kind == PlayEvent.CheckpointReached || kind == PlayEvent.JumpAcquired || kind == PlayEvent.ShoesAcquired ||
                kind == PlayEvent.InnVaseCollected || kind == PlayEvent.InnChocolateCollected || kind == PlayEvent.InnPortraitCollected ||
                kind == PlayEvent.StopBySpace || kind == PlayEvent.StopByClick || kind == PlayEvent.UnderfootDenied ||
                kind == PlayEvent.RunningEditDenied || kind == PlayEvent.WallBroken) RequestAutomaticSave();
        }
        private void Signalled(string signal, Component source)
        {
            if (!sessionActive || IsLoading) return;
            if (signal == "inn.enter") Chapter = 3;
            else if (signal.StartsWith("forest.", StringComparison.Ordinal) || signal.StartsWith("jump.", StringComparison.Ordinal) || signal == "inn.approach")
                Chapter = Math.Max(Chapter, 2);
            RequestAutomaticSave();
        }
        public static void NotifyStoryProgress(string episode)
        {
            if (!Instance || IsLoading) return;
            if (episode == "mill.approach") Instance.Chapter = Math.Max(Instance.Chapter, 4);
            else if (episode.StartsWith("mill.", StringComparison.Ordinal)) Instance.Chapter = Math.Max(Instance.Chapter, 5);
            else if (episode == "inn.intro" || episode == "inn.quest_done" || episode == "inn.shoes") Instance.Chapter = 3;
            else if (episode.StartsWith("bridge.", StringComparison.Ordinal) || episode.StartsWith("forest.", StringComparison.Ordinal) || episode.StartsWith("jump.", StringComparison.Ordinal))
                Instance.Chapter = Math.Max(Instance.Chapter, 2);
            Instance.RequestAutomaticSave();
        }
        public bool SaveManual(int slot)
        {
            if (slot < 1 || slot > 3) { Publish("存档 1 由系统自动保存，请选择存档 2、3、4。"); return false; }
            if (!CanSaveNow) { Publish("当前不能存档，请等待开场出屋或物块拖动结束。"); return false; }
            return Write(slot);
        }
        private bool Write(int slot)
        {
            try
            {
                var data = bridge.Capture(PlaySeconds, Chapter);
                store.Write(slot, data); lastSnapshot = data;
                SlotsChanged?.Invoke();
                Publish(slot == 0 ? "已自动保存至存档 1" : "存档 " + (slot + 1) + " 已保存");
                return true;
            }
            catch (Exception error)
            { Debug.LogWarning("存档失败：" + error.Message, this); Publish("保存失败，请检查磁盘空间或存档目录权限。"); return false; }
        }
        /// <summary>在返回主菜单/退出之前调用，必须早于剧情和道具状态的清理。</summary>
        public static void SaveBeforeLeaving()
        {
            var manager = Instance;
            if (!manager || IsLoading || !manager.sessionActive) return;
            if (manager.CanSaveNow) { manager.Write(0); return; }
            if (manager.lastSnapshot == null) return;
            try
            {
                manager.lastSnapshot.playSeconds = manager.PlaySeconds;
                manager.lastSnapshot.savedAtUtc = DateTime.UtcNow.ToString("O");
                manager.store.Write(0, manager.lastSnapshot);
            }
            catch (Exception error) { Debug.LogWarning("自动保存失败：" + error.Message); }
        }
        public bool Load(int slot)
        {
            if (IsLoading) return false;
            var info = store.Read(slot);
            if (!info.IsValid) { Publish(info.Exists ? info.Error : "这里还没有故事存档。"); return false; }
            if (!Application.CanStreamedLevelBeLoaded(info.Data.scenePath)) { Publish("存档对应的关卡未加入构建场景列表，无法读取。"); return false; }
            IsLoading = true; capturePending = false;
            StartCoroutine(LoadRoutine(info.Data));
            return true;
        }
        private IEnumerator LoadRoutine(SaveGameData data)
        {
            bool complete = false;
            try
            {
                // 切换场景前取消旧演出，避免旧协程在新场景中继续操作角色。
                if (PresentationRuntime.Instance) PresentationRuntime.Instance.CancelCurrentStory();
                Time.timeScale = 0f;
                var operation = SceneManager.LoadSceneAsync(data.scenePath, LoadSceneMode.Single);
                if (operation == null) yield break;
                while (!operation.isDone) yield return null;
                yield return null; yield return null;
                bridge = new SaveSceneBridge(SceneManager.GetActiveScene());
                if (!bridge.Player || !bridge.Flow) { Publish("关卡缺少玩家或游戏流程组件，读档未完成。"); yield break; }
                bridge.Flow.StartGame();
                bridge.Restore(data);
                PlaySeconds = data.playSeconds; Chapter = data.chapter; lastSnapshot = data;
                sessionActive = true; nextAutomatic = Time.unscaledTime + automaticInterval;
                complete = true;
            }
            finally
            {
                IsLoading = false;
                if (!complete) { sessionActive = false; Time.timeScale = 1f; }
                SlotsChanged?.Invoke();
            }
            Publish("故事已读取");
        }
        private void OnApplicationPause(bool paused) { if (paused) SaveBeforeLeaving(); }
        private void OnApplicationQuit() => SaveBeforeLeaving();
        private void Publish(string text) => Message?.Invoke(text);
    }
}
