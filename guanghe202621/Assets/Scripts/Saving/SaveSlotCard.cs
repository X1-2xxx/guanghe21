using UnityEngine;
using UnityEngine.UI;

namespace GameSaving
{
    /// <summary>存档卡片视图。头像、文字、按钮均来自预制体，布局与素材可直接改。</summary>
    public sealed class SaveSlotCard : MonoBehaviour
    {
        // 内部下标从 0 起；玩家看到的是存档 1（自动）、存档 2/3/4（手动）。
        [Range(0, 3), InspectorName("内部槽位（0=存档1自动；1—3=存档2—4）")] public int slot;
        [SerializeField, InspectorName("空位名称")] private string emptyTitle = "存档 1";
        [SerializeField, InspectorName("标题")] private Text title;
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
            canSave = allowSaving;
            if (title) title.text = info.IsValid ? info.Title + (info.RecoveredBackup ? "（备份）" : string.Empty) : emptyTitle;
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
            // 兼容已经做过美术调整的旧版卡片，保留原来分开的两项引用。
            if (!details && chapter) chapter.text = info.IsValid ? info.Chapter : info.Exists ? "此存档暂时无法读取" : "尚未开始";
            if (!details && duration) duration.text = info.IsValid ? "游玩时长  " + info.PlayTime : "游玩时长  --:--:--";
            if (portrait) portrait.gameObject.SetActive(info.IsValid);
            if (loadButton) loadButton.interactable = info.IsValid && !GameSaveManager.IsLoading;
            if (saveButton)
            {
                saveButton.gameObject.SetActive(slot != 0 && allowSaving);
                saveButton.interactable = allowSaving && !GameSaveManager.IsLoading;
            }
        }
        private void Save() { if (canSave && owner) owner.RequestSave(slot); }
        private void Load() { if (owner) owner.RequestLoad(slot); }
    }
}
