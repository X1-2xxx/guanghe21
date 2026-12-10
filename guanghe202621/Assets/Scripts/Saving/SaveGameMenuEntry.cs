using System;
using UnityEngine;
using UnityEngine.UI;

namespace GameSaving
{
    /// <summary>预制体上的存档入口；美术更换按钮贴图或名字不影响绑定。</summary>
    public sealed class SaveGameMenuEntry : MonoBehaviour
    {
        [SerializeField, InspectorName("打开按钮")] private Button openButton;
        [SerializeField, InspectorName("存档面板实例")] private SaveGamePanel panel;
        [SerializeField, InspectorName("允许手动保存（暂停菜单开启）")] private bool allowSaving;
        // 美术可在预制体中临时打开面板预览；进入游戏时仍从关闭状态开始。
        private void Awake() { if (panel) panel.Close(); }
        private void OnEnable() { if (openButton) openButton.onClick.AddListener(Open); }
        private void OnDisable() { if (openButton) openButton.onClick.RemoveListener(Open); if (panel) panel.Close(); }
        private Action startNewGameFromPause;
        internal void BindNewJourney(Action begin) => startNewGameFromPause = begin;
        private void Open() => TryOpen(startNewGameFromPause);
        internal bool TryOpen(Action startNewGame = null)
        {
            if (!panel) return false;
            panel.Show(allowSaving, startNewGame);
            return true;
        }
    }
}
