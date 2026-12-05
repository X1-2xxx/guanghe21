using UnityEngine;
using UnityEngine.UI;

namespace GameSaving
{
    /// <summary>存档卡片视图。头像、文字、按钮均来自预制体，布局与素材可直接改。</summary>
    public sealed class SaveSlotCard : MonoBehaviour
    {
        // 内部下标从 0 起；玩家看到的是存档 1（自动）、存档 2/3/4（手动）。
        [Range(0, 3), InspectorName("内部槽位（0=存档1自动；1—3=存档2—4）")] public int slot;
        [SerializeField, InspectorName("空位名称")] private string emptyTitle = "空";
        [SerializeField, InspectorName("标题")] private Text title;
        [SerializeField, InspectorName("空位／无效状态文字（可选）")] private Text emptyStateText;
        [SerializeField, InspectorName("第二行：游玩时长与章节")] private Text details;
        [SerializeField, InspectorName("自动／手动标记")] private Text slotType;
        [SerializeField, InspectorName("章节")] private Text chapter;
        [SerializeField, InspectorName("游玩时长")] private Text duration;
        [SerializeField, InspectorName("主角头像")] private Image portrait;
        [SerializeField, InspectorName("保存按钮（自动槽留空）")] private Button saveButton;
        [SerializeField, InspectorName("读取按钮")] private Button loadButton;
        private SaveGamePanel owner;
        private bool canSave;
        private string configuredSlotType;

        internal void Bind(SaveGamePanel panel)
        {
            owner = panel;
            if (saveButton) { saveButton.onClick.RemoveListener(Save); saveButton.onClick.AddListener(Save); }
            if (loadButton) { loadButton.onClick.RemoveListener(Load); loadButton.onClick.AddListener(Load); }
        }
        internal void Refresh(SaveSlotInfo info, bool allowSaving)
        {
            canSave = allowSaving && slot != 0;
            // 配置独立空位文字的新版卡片显示幕名；旧版仍使用存档编号。
            if (title)
            {
                title.text = info.IsValid ? (emptyStateText ? info.Act : info.Title) + (info.RecoveredBackup ? "（备份）" : string.Empty) : emptyTitle;
                if (emptyStateText) title.gameObject.SetActive(info.IsValid);
            }
            if (emptyStateText)
            {
                emptyStateText.text = info.Exists ? "无法读取" : emptyTitle;
                emptyStateText.gameObject.SetActive(!info.IsValid);
            }
            if (slotType)
            {
                // 保留美术在预制体里写好的“手动存档1/2/3”等名称。
                configuredSlotType ??= slotType.text ?? string.Empty;
                slotType.text = configuredSlotType + (info.RecoveredBackup ? "（备份恢复）" : string.Empty);
            }
            if (details)
                details.text = info.IsValid
                    ? info.PlayTime + " · " + info.Chapter
                    : info.Exists ? "此存档暂时无法读取" : "--:--:-- · 尚未开始";
            // 新版卡片：幕名、地点、旅途耗时分别占一行；空位只显示“空”。
            if (!details && chapter)
                chapter.text = info.IsValid ? (emptyStateText ? info.Location : info.Chapter)
                    : emptyStateText ? string.Empty : info.Exists ? "此存档暂时无法读取" : "尚未开始";
            if (!details && duration)
                duration.text = info.IsValid ? (emptyStateText ? "旅途耗时 " : "游玩时长  ") + info.PlayTime
                    : emptyStateText ? string.Empty : "游玩时长  --:--:--";
            if (portrait) portrait.gameObject.SetActive(info.IsValid);
            if (loadButton)
            {
                // 自动槽保留读取入口；手动空位在成功保存并刷新后才出现读取按钮。
                loadButton.gameObject.SetActive(slot == 0 || info.IsValid);
                loadButton.interactable = info.IsValid && !GameSaveManager.IsLoading;
            }
            if (saveButton)
            {
                saveButton.gameObject.SetActive(canSave);
                saveButton.interactable = canSave && !GameSaveManager.IsLoading;
            }
        }
        private void Save() { if (canSave && owner) owner.RequestSave(slot); }
        private void Load() { if (owner) owner.RequestLoad(slot); }
    }
}
