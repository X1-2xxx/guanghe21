using UnityEngine;
using UnityEngine.UI;

namespace LevelKit
{
    [DefaultExecutionOrder(150), DisallowMultipleComponent, RequireComponent(typeof(Text))]
    [AddComponentMenu("Level Kit/Action Mode Label")]
    public sealed class ActionModeLabel : MonoBehaviour
    {
        [SerializeField] private PlayerActionController player;
        [SerializeField] private Font chineseFont;
        [SerializeField, InspectorName("回合图标")] private Image turnIcon;
        [SerializeField, InspectorName("玩家回合图标")] private Sprite playerTurnIcon;
        [SerializeField, InspectorName("主角回合图标")] private Sprite characterTurnIcon;
        [SerializeField, InspectorName("主角头像叠层")] private Image characterIconLayer;
        [SerializeField, InspectorName("深色底板叠层")] private Image darkBackground;
        [SerializeField, Min(0f), InspectorName("滑动切换秒数")] private float slideSeconds = .28f;
        [SerializeField, InspectorName("玩家回合圆圈位置")] private Vector2 playerIconPosition = new Vector2(-108f, 0f);
        [SerializeField, InspectorName("主角回合圆圈位置")] private Vector2 characterIconPosition = new Vector2(108f, 0f);
        [SerializeField, InspectorName("玩家回合文字位置")] private Vector2 playerTextPosition = new Vector2(42f, -8f);
        [SerializeField, InspectorName("骑士回合文字位置")] private Vector2 characterTextPosition = new Vector2(-42f, -8f);
        [SerializeField, InspectorName("回合面板显隐")] private CanvasGroup turnGroup;
        [SerializeField, Min(0f), InspectorName("剧情收起与展开秒数")] private float retractSeconds = .28f;
        [SerializeField, Min(0f), InspectorName("收起时超出顶部的距离")] private float retractMargin = 8f;
        [SerializeField, InspectorName("玩家回合文字")] private string playerTurnText = "玩家回合";
        [SerializeField, InspectorName("主角回合文字")] private string characterTurnText = "骑士回合";

        private Text label;
        private Font systemFont;
        private static ActionModeLabel activeDisplay;
        private readonly Vector3[] screenCorners = new Vector3[4];
        private float visualState, targetState;
        private RectTransform turnRect;
        private Vector2 expandedPosition;
        private float retraction;
        private bool retractForDialogue;

        private void Awake()
        {
            label = GetComponent<Text>();
            label.raycastTarget = false;
            if (chineseFont)
            {
                label.font = chineseFont;
                return;
            }

            string sample = playerTurnText + characterTurnText;
            if (label.font && SupportsText(label.font, sample)) return;

            systemFont = Font.CreateDynamicFontFromOSFont(
                new[] { "Microsoft YaHei", "SimHei", "Noto Sans CJK SC", "PingFang SC" }, label.fontSize);
            if (systemFont) label.font = systemFont;
        }

        private void OnEnable()
        {
            if (turnGroup)
            {
                activeDisplay = this;
                turnRect = turnGroup.transform as RectTransform;
                if (turnRect) expandedPosition = turnRect.anchoredPosition;
            }
            Bind(player ? player : FindAnyObjectByType<PlayerActionController>());
            GameEventCenter.StateChanged += OnGameStateChanged;
            OnGameStateChanged(GameStateManager.Current);
            retractForDialogue = ShouldRetractForDialogue();
            retraction = retractForDialogue ? 1f : 0f;
            ApplyRetraction();
        }

        private void OnDisable()
        {
            if (activeDisplay == this) activeDisplay = null;
            if (player) player.ActionChanged -= Refresh;
            GameEventCenter.StateChanged -= OnGameStateChanged;
            // 返回菜单、重新启用或脚本热重载时，保留预制体设置的展开位置。
            if (turnRect) turnRect.anchoredPosition = expandedPosition;
            retractForDialogue = false;
            retraction = 0f;
        }

        private void LateUpdate()
        {
            // 场景重载或延后生成角色时，重新接入实际行走状态。
            if (!player) Bind(FindAnyObjectByType<PlayerActionController>());
            visualState = slideSeconds <= 0f ? targetState :
                Mathf.MoveTowards(visualState, targetState, Time.unscaledDeltaTime / slideSeconds);
            ApplyVisuals();
            retractForDialogue = ShouldRetractForDialogue();
            float target = retractForDialogue ? 1f : 0f;
            retraction = retractSeconds <= 0f ? target :
                Mathf.MoveTowards(retraction, target, Time.unscaledDeltaTime / retractSeconds);
            ApplyRetraction();
        }

        private bool ShouldRetractForDialogue()
        {
            var runtime = GamePresentation.PresentationRuntime.Instance;
            if (!runtime || !runtime.isActiveAndEnabled) return false;
            // 正式剧情从开场旁白起就收起回合 UI；不能等立绘出现才隐藏。
            // 普通游玩小气泡不占用 Director，因此不会影响回合提示。
            if (runtime.Director != null && runtime.Director.BlocksInput) return true;
            var view = runtime.storyView;
            if (!view || !view.isActiveAndEnabled) return false;
            // 兼容单独预览旁白/对白，以及等待操作时仍显示的正式对话框。
            return PanelVisible(view.blackPanel) || PanelVisible(view.narratorPanel) ||
                PanelVisible(view.skySubtitlePanel) || PanelVisible(view.dialoguePanel) || PanelVisible(view.choicesPanel);
        }

        private static bool PanelVisible(GameObject panel) => panel && panel.activeInHierarchy;

        private void ApplyRetraction()
        {
            // 剧情开始当帧即隐藏，避免开场字幕动画期间露出回合 UI。
            if (turnGroup) turnGroup.alpha = GameStateManager.Current == GameState.Playing && !retractForDialogue ? 1f : 0f;
            if (!turnRect) return;
            var parent = turnRect.parent as RectTransform;
            if (!parent) return;
            float anchorY = Mathf.Lerp(turnRect.anchorMin.y, turnRect.anchorMax.y, turnRect.pivot.y);
            float expandedBottom = parent.rect.yMin + parent.rect.height * anchorY + expandedPosition.y -
                Mathf.Abs(turnRect.rect.height * turnRect.localScale.y) * turnRect.pivot.y;
            float distance = Mathf.Max(0f, parent.rect.yMax - expandedBottom) + retractMargin;
            turnRect.anchoredPosition = expandedPosition + Vector2.up *
                (distance * Mathf.SmoothStep(0f, 1f, retraction));
        }

        public void Bind(PlayerActionController target)
        {
            if (player) player.ActionChanged -= Refresh;
            player = target;
            if (!label) label = GetComponent<Text>();
            if (isActiveAndEnabled && player) player.ActionChanged += Refresh;
            Refresh(player && player.IsActing);
            visualState = targetState;
            ApplyVisuals();
        }

        public static bool TryGetScreenBottom(out Vector2 bottom)
        {
            bottom = Vector2.zero;
            if (!activeDisplay || !activeDisplay.turnGroup || !activeDisplay.turnGroup.gameObject.activeInHierarchy ||
                activeDisplay.turnGroup.alpha <= 0f || activeDisplay.retraction >= 1f) return false;
            var rect = (RectTransform)activeDisplay.turnGroup.transform;
            var canvas = rect.GetComponentInParent<Canvas>();
            if (!canvas) return false;
            canvas = canvas.rootCanvas;
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            rect.GetWorldCorners(activeDisplay.screenCorners);
            bottom = RectTransformUtility.WorldToScreenPoint(camera, activeDisplay.screenCorners[0]);
            for (int index = 1; index < activeDisplay.screenCorners.Length; index++)
            {
                Vector2 point = RectTransformUtility.WorldToScreenPoint(camera, activeDisplay.screenCorners[index]);
                if (point.y < bottom.y) bottom = point;
            }
            return true;
        }

        private void OnDestroy()
        {
            if (systemFont) Destroy(systemFont);
        }

        private void Refresh(bool acting)
        {
            label.text = acting ? characterTurnText : playerTurnText;
            targetState = acting ? 1f : 0f;
            if (characterIconLayer)
            {
                if (turnIcon && playerTurnIcon) turnIcon.sprite = playerTurnIcon;
                if (characterTurnIcon) characterIconLayer.sprite = characterTurnIcon;
            }
            else
            {
                Sprite icon = acting ? characterTurnIcon : playerTurnIcon;
                if (turnIcon && icon) turnIcon.sprite = icon;
            }
        }

        private void ApplyVisuals()
        {
            float progress = Mathf.SmoothStep(0f, 1f, visualState);
            if (darkBackground)
            {
                Color color = darkBackground.color;
                color.a = progress;
                darkBackground.color = color;
            }
            if (!turnIcon || !characterIconLayer) return;
            turnIcon.rectTransform.anchoredPosition = Vector2.Lerp(playerIconPosition, characterIconPosition, progress);
            Color paperColor = turnIcon.color;
            paperColor.a = 1f - progress;
            turnIcon.color = paperColor;
            Color portraitColor = characterIconLayer.color;
            portraitColor.a = progress;
            characterIconLayer.color = portraitColor;
            // 圆圈经过文字区域时先隐去旧字，再在空出的一侧显示新回合。
            label.text = progress < .5f ? playerTurnText : characterTurnText;
            label.rectTransform.anchoredPosition = Vector2.Lerp(playerTextPosition, characterTextPosition, progress);
            Color textColor = Color.Lerp(new Color(.3f, .063f, .031f), new Color(1f, .93f, .8f), progress);
            textColor.a = Mathf.Clamp01((Mathf.Abs(progress * 2f - 1f) - .7f) / .3f);
            label.color = textColor;
        }

        private void OnGameStateChanged(GameState state)
        {
            if (turnGroup) turnGroup.alpha = state == GameState.Playing && !ShouldRetractForDialogue() ? 1f : 0f;
        }

        private static bool SupportsText(Font font, string text)
        {
            foreach (char character in text)
                if (!font.HasCharacter(character)) return false;
            return true;
        }
    }
}
