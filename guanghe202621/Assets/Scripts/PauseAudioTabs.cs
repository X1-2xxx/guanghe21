using UnityEngine;
using UnityEngine.UI;

/// <summary>切换暂停界面的音乐／音效设置页签，复用已有面板和滑条。</summary>
[DisallowMultipleComponent]
public sealed class PauseAudioTabs : MonoBehaviour
{
    [SerializeField, InspectorName("音乐页签按钮")] private Button musicButton;
    [SerializeField, InspectorName("音效页签按钮")] private Button sfxButton;
    [SerializeField, InspectorName("现有音量设置面板")] private GameObject settingsPanel;
    [SerializeField, InspectorName("音乐控件（名称与滑条）")] private GameObject[] musicControls;
    [SerializeField, InspectorName("音效控件（名称与滑条）")] private GameObject[] sfxControls;
    [SerializeField, InspectorName("设置面板标题")] private Text title;

    private void OnEnable()
    {
        // 只管理自身监听，不移除游戏流程为同一按钮绑定的打开面板操作。
        if (musicButton)
        {
            musicButton.onClick.RemoveListener(ShowMusic);
            musicButton.onClick.AddListener(ShowMusic);
        }
        if (sfxButton)
        {
            sfxButton.onClick.RemoveListener(ShowSfx);
            sfxButton.onClick.AddListener(ShowSfx);
        }
    }

    private void OnDisable()
    {
        if (musicButton) musicButton.onClick.RemoveListener(ShowMusic);
        if (sfxButton) sfxButton.onClick.RemoveListener(ShowSfx);
    }

    /// <summary>显示音乐设置；音量数值和滑条回调仍由原有音频逻辑管理。</summary>
    public void ShowMusic() => Show(true);

    /// <summary>显示音效设置，也可在预制体的按钮事件中直接调用。</summary>
    public void ShowSfx() => Show(false);

    private void Show(bool music)
    {
        // 先切换内容再打开面板，避免打开当帧出现另一组控件。
        SetVisible(musicControls, music);
        SetVisible(sfxControls, !music);
        if (title) title.text = music ? "音乐音量" : "音效音量";
        if (settingsPanel) settingsPanel.SetActive(true);
    }

    private static void SetVisible(GameObject[] controls, bool visible)
    {
        if (controls == null) return;
        foreach (GameObject control in controls)
            if (control) control.SetActive(visible);
    }
}
