using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace GameSaving
{
    /// <summary>现有 Canvas 中的存读档弹层；自身不创建 UI，也不查找名称绑定按钮。</summary>
    public sealed class SaveGamePanel : MonoBehaviour
    {
        [SerializeField, InspectorName("四张卡片（存档1自动；存档2、3、4手动）")] private SaveSlotCard[] cards;
        [SerializeField, InspectorName("返回按钮")] private Button closeButton;
        [SerializeField, InspectorName("提示文字")] private Text status;
        [SerializeField, InspectorName("确认遮罩")] private GameObject confirmation;
        [SerializeField, InspectorName("确认文字")] private Text confirmationText;
        [SerializeField, InspectorName("确认按钮")] private Button confirmButton;
        [SerializeField, InspectorName("取消按钮")] private Button cancelButton;
        [SerializeField, InspectorName("确认弹窗动画")] private Animator confirmationAnimator;
        [SerializeField, InspectorName("确认弹窗动画状态")] private string confirmationAnimatorState = "save2";
        [SerializeField, InspectorName("存档面板动画")] private Animator designAnimator;
        [SerializeField, InspectorName("存档面板动画状态")] private string designAnimatorState = "save-start";
        [SerializeField, InspectorName("整版排版（按窗口等比适配）")] private RectTransform designLayout;
        [SerializeField, InspectorName("开始新游戏按钮")] private Button newGameButton;
        private static readonly List<SaveGamePanel> open = new List<SaveGamePanel>();
        public static bool AnyOpen { get { open.RemoveAll(panel => !panel || !panel.isActiveAndEnabled); return open.Count > 0; } }
        private Action pending, startNewGame;
        private bool allowSaving;
        private GameSaveManager manager;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOpenPanels() => open.Clear();
        public void Show(bool saving, Action newGame = null)
        {
            allowSaving = saving;
            startNewGame = newGame;
            gameObject.SetActive(true); transform.SetAsLastSibling();
            if (designAnimator && !string.IsNullOrEmpty(designAnimatorState))
            {
                designAnimator.updateMode = AnimatorUpdateMode.UnscaledTime;
                designAnimator.Rebind();
                designAnimator.Play(designAnimatorState, 0, 0f);
                designAnimator.Update(0f);
            }
            GameEventCenter.RequestSfx(GameplaySfx.SavePanelOpen);
            Refresh();
        }
        private void OnEnable()
        {
            if (!Application.isPlaying) return;
            var canvas = GetComponent<Canvas>();
            if (canvas)
            {
                var parent = transform.parent ? transform.parent.GetComponentInParent<Canvas>(true) : null;
                if (parent) canvas.sortingLayerID = parent.sortingLayerID;
                canvas.overrideSorting = true; canvas.sortingOrder = 31000;
            }
            Canvas.ForceUpdateCanvases();
            FitLayout();
            open.Remove(this); open.Add(this);
            TooltipManager.SetSuppressed(this, true);
            manager = GameSaveManager.Instance;
            if (manager) { manager.SlotsChanged += Refresh; manager.Message += SetStatus; }
            if (closeButton) closeButton.onClick.AddListener(CloseWithFeedback);
            if (newGameButton) newGameButton.onClick.AddListener(RequestNewGame);
            if (confirmButton) confirmButton.onClick.AddListener(Confirm);
            if (cancelButton) cancelButton.onClick.AddListener(CancelWithFeedback);
            if (cards != null) foreach (var card in cards) if (card) card.Bind(this);
            Cancel(); SetStatus(string.Empty); Refresh();
        }
        private void LateUpdate() => FitLayout();
        private void OnRectTransformDimensionsChange() => FitLayout();
        private void FitLayout()
        {
            if (!designLayout || transform is not RectTransform viewport) return;
            Vector2 available = viewport.rect.size, design = designLayout.rect.size;
            if (available.x <= 0f || available.y <= 0f || design.x <= 0f || design.y <= 0f) return;
            // 用整版设计尺寸适配，卡片、人物与风车不各自拉伸或移位。
            float scale = Mathf.Min(available.x / design.x, available.y / design.y);
            Vector3 target = new Vector3(scale, scale, 1f);
            if (designLayout.localScale != target) designLayout.localScale = target;
        }
        private void OnDisable()
        {
            open.Remove(this); TooltipManager.SetSuppressed(this, false);
            if (manager) { manager.SlotsChanged -= Refresh; manager.Message -= SetStatus; }
            if (closeButton) closeButton.onClick.RemoveListener(CloseWithFeedback);
            if (newGameButton) newGameButton.onClick.RemoveListener(RequestNewGame);
            if (confirmButton) confirmButton.onClick.RemoveListener(Confirm);
            if (cancelButton) cancelButton.onClick.RemoveListener(CancelWithFeedback);
            pending = null;
            startNewGame = null;
        }
        public void Refresh()
        {
            if (newGameButton) newGameButton.gameObject.SetActive(CanStartNewGame);
            if (!manager) manager = GameSaveManager.Instance;
            if (!manager || cards == null) return;
            foreach (var card in cards) if (card) card.Refresh(manager.GetSlot(card.slot), allowSaving);
        }
        private bool CanStartNewGame => startNewGame != null && GameStateManager.Current ==
            (allowSaving ? GameState.Paused : GameState.MainMenu);

        private void RequestNewGame()
        {
            if (!CanStartNewGame || GameSaveManager.IsLoading || pending != null) return;
            if (allowSaving || (manager && manager.GetSlot(0).Exists))
            {
                Ask("开始新旅途？\n新的自动存档会替换存档 1，\n手动存档会保留。", BeginNewGame);
            }
            else
            {
                BeginNewGame();
            }
        }

        private void BeginNewGame()
        {
            if (!CanStartNewGame || GameSaveManager.IsLoading) return;
            var begin = startNewGame;
            Close();
            begin();
        }

        internal void RequestSave(int slot)
        {
            if (!manager || !allowSaving) return;
            PlayClick();
            var info = manager.GetSlot(slot);
            if (info.Exists) Ask("覆盖“存档 " + (slot + 1) + "”？\n原来的进度将被替换。", () => manager.SaveManual(slot));
            else manager.SaveManual(slot);
        }
        internal void RequestLoad(int slot)
        {
            if (!manager) return;
            PlayClick();
            if (GameStateManager.Current == GameState.MainMenu) { BeginLoad(slot); return; }
            Ask("读取这段故事？\n当前尚未保存的进度将被替换。", () => BeginLoad(slot));
        }
        private void BeginLoad(int slot) { if (manager.Load(slot)) Close(); }
        private void Ask(string line, Action action)
        {
            if (!confirmation || !confirmationText) { SetStatus("确认弹窗引用缺失，请检查存档面板预制体。"); return; }
            pending = action; confirmationText.text = line; confirmation.SetActive(true); confirmation.transform.SetAsLastSibling();
            if (confirmationAnimator && !string.IsNullOrEmpty(confirmationAnimatorState))
            {
                confirmationAnimator.Rebind();
                confirmationAnimator.Play(confirmationAnimatorState, 0, 0f);
                confirmationAnimator.Update(0f);
            }
        }
        private static void PlayClick() => GameEventCenter.RequestSfx(GameplaySfx.DialogueOptionClick);

        private void Confirm()
        {
            PlayClick();
            var action = pending;
            Cancel();
            action?.Invoke();
            Refresh();
        }
        private void CancelWithFeedback()
        {
            PlayClick();
            Cancel();
        }
        private void CloseWithFeedback()
        {
            PlayClick();
            Close();
        }
        private void Cancel()
        {
            pending = null;
            if (!confirmation) return;
            ClearSelectionInside(confirmation);
            confirmation.SetActive(false);
        }
        private void SetStatus(string text) { if (status) status.text = text; }
        public void Close()
        {
            Cancel();
            ClearSelectionInside(gameObject);
            gameObject.SetActive(false);
        }
        private static void ClearSelectionInside(GameObject root)
        {
            var events = EventSystem.current;
            var selected = events ? events.currentSelectedGameObject : null;
            if (selected && root && selected.transform.IsChildOf(root.transform))
                events.SetSelectedGameObject(null);
        }
        public static bool TryCloseTop()
        {
            if (!AnyOpen) return false;
            var panel = open[open.Count - 1];
            if (panel.confirmation && panel.confirmation.activeSelf) panel.CancelWithFeedback();
            else panel.CloseWithFeedback();
            return true;
        }
    }
}
