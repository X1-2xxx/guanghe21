using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace GamePresentation
{
    /// <summary>只操作预制体里已经存在的控件，所有布局、贴图与字体可由美术直接编辑。</summary>
    public sealed partial class StoryPanelView : MonoBehaviour
    {
        public CanvasGroup group;
        public CanvasGroup blackGroup;
        public GameObject blackPanel, dialoguePanel, choicesPanel, narratorPanel;
        [InspectorName("底部对白大框")] public GameObject dialogueFrame;
        public Text blackText, speakerText, dialogueText, narratorText;
        [Header("天空字幕与装备提示（均由预制体提供）")]
        public GameObject skySubtitlePanel, equipmentNotice;
        public Text skySubtitleText;
        [SerializeField, InspectorName("获得提示文字")] private Text equipmentNoticeText;
        [SerializeField, InspectorName("获得提示图标")] private Image equipmentNoticeIcon;
        [SerializeField, InspectorName("硬纸板获得图标")] private Sprite cardboardNoticeSprite;
        [SerializeField, InspectorName("跳跃键获得图标")] private Sprite jumpKeyNoticeSprite;
        [SerializeField, InspectorName("驽骍难得获得图标")] private Sprite rocinanteNoticeSprite;
        [SerializeField, Min(1f), InspectorName("装备提示显示秒数")] private float equipmentNoticeSeconds = 4f;
        [Header("点击提示羽毛笔")]
        [SerializeField, InspectorName("羽毛笔对象")] private RectTransform quillPromptTarget;
        [SerializeField, InspectorName("提示动画片段")] private AnimationClip quillPromptClip;
        [SerializeField, Min(0.1f), InspectorName("无动画片段时的提示时长")] private float quillPromptDuration = 1.2f;
        [SerializeField, Min(0f), InspectorName("上下移动幅度")] private float quillPromptBobHeight = 18f;
        [SerializeField, Range(0f, 1f), InspectorName("进入对白时触发概率")] private float quillPromptChance = .2f;
        [SerializeField, Min(0), InspectorName("连续未触发多少次后必触发")] private int quillPromptGuaranteeAfterMisses = 6;
        public Image portrait, endingImage;
        [Header("结尾黑幕与字幕")]
        public Text endingTitleText;
        [SerializeField, Min(0f)] private float endingFadeSeconds = 1f;
        [SerializeField, Min(0f)] private float endingTitleFadeSeconds = .8f;
        private bool endingActive;
        private float endingElapsed;
        // Ignore the key that advanced the preceding scene and wait for the title to finish fading.
        public bool EndingReadyForRestart => endingActive &&
            endingElapsed >= Mathf.Max(0f, endingFadeSeconds) + Mathf.Max(0f, endingTitleFadeSeconds) + .25f;
        [InspectorName("双人立绘显示与亮度")] public StoryPortraitStage portraitStage;
        public Button continueButton, blackContinueButton, narratorContinueButton;
        public Button choiceA, choiceB, choiceC;
        [InspectorName("点击纸张对话框继续")] public Button dialogueAdvanceButton;
        public Text choiceAText, choiceBText, choiceCText, resetHint;
        [Header("结局插图字幕与制作名单")]
        public Text endingCaptionText, endingCreditsText;
        public GameObject endingCaptionBackground;
        [SerializeField, Min(1f), InspectorName("字幕每秒字数")] private float subtitleCharactersPerSecond = 32f;
        [SerializeField, Min(0f), InspectorName("对话框滑入秒数")] private float panelSlideSeconds = .32f;
        [SerializeField, Min(0f), InspectorName("对话框滑入距离（画布像素）")] private float panelSlideDistance = 220f;
        private readonly StoryPanelTransition entrance = new StoryPanelTransition();
        [SerializeField, InspectorName("每组对白首次出场动画")] private StoryDialogueEntrance dialogueEntrance;
        private bool dialogueEntrancePlayed;
        public bool IsEntering => entrance.IsEntering || (dialogueEntrance && dialogueEntrance.IsEntering);
        internal void TickEntrance(float delta) { entrance.Tick(delta); if (dialogueEntrance) dialogueEntrance.Tick(delta); }
        internal void CompleteEntrance() { entrance.Complete(); if (dialogueEntrance) dialogueEntrance.Complete(); }
        private void OnDisable()
        {
            entrance.Reset();
            if (dialogueEntrance) dialogueEntrance.Complete();
            ResetQuillPrompt();
        }
        private void BeginEntrance(GameObject panel, Vector2 offset) => entrance.Begin(panel, panelSlideSeconds, offset);
        private Action onContinue;
        private Action<int> onChoice;
        private string lastLine, lastSpeaker;
        private Sprite lastPortrait;
        private Text pagedText;
        private List<string> textPages;
        private int pageIndex;
        private StoryChoiceLayout choiceLayout;
        private StoryNameplateLayout nameplateLayout;
        private StoryTextReveal pageReveal;
        private int[] subtitleCharacters = Array.Empty<int>();
        private float revealedCharacters;
        private float equipmentRemaining;
        private float quillPromptElapsed;
        private bool quillPromptActive;
        private bool quillPromptArmed;
        private int quillPromptMisses;
        private bool quillRestCached;
        private Vector2 quillRestPosition;
        private Quaternion quillRestRotation;
        private Vector3 quillRestScale;

        public int CurrentPageLength => pagedText && pagedText.text != null ? pagedText.text.Length : 0;
        public bool IsPageRevealed => !pageReveal || revealedCharacters >= subtitleCharacters.Length;
        public bool HeroPortraitVisible => portraitStage ? portraitStage.HeroVisible : portrait && portrait.gameObject.activeInHierarchy;

        public void Bind(Action advance, Action<int> choose)
        {
            onContinue = advance; onChoice = choose;
            continueButton.onClick.AddListener(Continue);
            blackContinueButton.onClick.AddListener(Continue);
            if (dialogueAdvanceButton) dialogueAdvanceButton.onClick.AddListener(Continue);
            choiceA.onClick.AddListener(() => { CancelQuillPrompt(); onChoice?.Invoke(0); });
            choiceB.onClick.AddListener(() => { CancelQuillPrompt(); onChoice?.Invoke(1); });
            if (choiceC) choiceC.onClick.AddListener(() => { CancelQuillPrompt(); onChoice?.Invoke(2); });
            UIFontUtility.ApplyToHierarchy(gameObject);
            Hide(); ClearEquipmentNotice(); SetResetHint(false);
        }
        public void RememberDialogue(string text, string speaker, Sprite image)
        {
            lastLine = text; lastSpeaker = speaker; lastPortrait = image;
            // 读档恢复到公主已经开口的节点时，立绘不能还停在“未出场”状态。
            if (portraitStage && PresentationLibrary.IsSupportingSpeaker(speaker)) portraitStage.RevealInnkeeper();
        }
        public void ResetDialogueMemory() { lastLine = lastSpeaker = null; lastPortrait = null; }
        public void BeginEpisode(bool twoCharacters, Sprite hero, Sprite innkeeper, bool hideInnkeeper = false)
        {
            ResetDialogueMemory(); dialogueEntrancePlayed = false;
            ResetQuillPrompt();
            if (dialogueEntrance) dialogueEntrance.Complete();
            if (portraitStage) portraitStage.BeginEpisode(twoCharacters, hero, innkeeper, hideInnkeeper);
        }
        private void Continue()
        {
            CancelQuillPrompt();
            onContinue?.Invoke();
        }
        private void LateUpdate()
        {
            choiceLayout?.RefreshIfNeeded();
            if (!IsEntering) nameplateLayout?.Refresh();
            TickEnding();
            TickQuillPrompt();
            if (equipmentRemaining <= 0f || group.alpha <= 0f) return;
            equipmentRemaining -= Time.unscaledDeltaTime;
            if (equipmentRemaining <= 0f) ClearEquipmentNotice();
        }
        public void Hide() => Hide(false);
        private void Hide(bool keepEntrance)
        {
            StopQuillPromptAnimation();
            endingActive = false;
            if (endingTitleText) endingTitleText.gameObject.SetActive(false);
            if (endingCaptionText) endingCaptionText.gameObject.SetActive(false);
            if (endingCreditsText) endingCreditsText.gameObject.SetActive(false);
            if (endingCaptionBackground) endingCaptionBackground.SetActive(false);
            if (!keepEntrance) { entrance.Reset(); if (dialogueEntrance) dialogueEntrance.Complete(); }
            blackPanel.SetActive(false); dialoguePanel.SetActive(false);
            choicesPanel.SetActive(false); narratorPanel.SetActive(false);
            if (skySubtitlePanel) skySubtitlePanel.SetActive(false);
            if (portraitStage) portraitStage.Hide();
            if (endingImage) endingImage.gameObject.SetActive(false);
            group.blocksRaycasts = false;
            pagedText = null;
            textPages = null;
            pageIndex = 0;
            StopSubtitle();
        }
        public void Show(StoryStep step, Sprite actorPortrait, Sprite windmillAtChoice = null)
        {
            StopQuillPromptAnimation();
            quillPromptArmed = false;
            bool keepDialogue = dialoguePanel.activeSelf && (step.kind == StoryStepKind.Dialogue || step.kind == StoryStepKind.Choice) &&
                (step.kind == StoryStepKind.Choice || !dialogueFrame || dialogueFrame.activeSelf);
            Hide(keepDialogue); group.alpha = 1f; group.blocksRaycasts = true;
            if (step.kind == StoryStepKind.BlackTitle)
            {
                blackGroup.alpha = 1f;
                blackContinueButton.gameObject.SetActive(!step.autoAdvance);
                blackPanel.SetActive(true);
                SetTextPages(blackText, step.text);
                return;
            }
            if (step.kind == StoryStepKind.Narration)
            {
                if (narratorContinueButton) narratorContinueButton.gameObject.SetActive(false);
                narratorPanel.SetActive(true);
                SetTextPages(narratorText, step.text);
                BeginEntrance(narratorPanel, Vector2.up * panelSlideDistance * .5f);
                return;
            }
            if (step.kind == StoryStepKind.SkySubtitle)
            {
                skySubtitlePanel.SetActive(true);
                SetTextPages(skySubtitleText, step.text);
                BeginEntrance(skySubtitlePanel, Vector2.zero);
                return;
            }
            dialoguePanel.SetActive(true);
            bool choices = step.kind == StoryStepKind.Choice;
            // 选项放到右侧后，底部保留角色上一句台词，避免对话框突然变空。
            bool retain = choices && !step.hidePreviousDialogue && string.IsNullOrWhiteSpace(step.text) && !string.IsNullOrEmpty(lastLine);
            bool showDialogue = retain || !string.IsNullOrWhiteSpace(step.text);
            dialoguePanel.SetActive(showDialogue || choices);
            if (dialogueFrame) dialogueFrame.SetActive(showDialogue);
            string speaker = retain ? lastSpeaker : step.speaker;
            speakerText.text = speaker;
            nameplateLayout ??= new StoryNameplateLayout(speakerText);
            if (!IsEntering) nameplateLayout.Refresh();
            Sprite image = !showDialogue ? null : (retain ? lastPortrait : actorPortrait);
            if (portraitStage && step.hideSupportingPortrait) portraitStage.DismissInnkeeper();
            if (portraitStage) portraitStage.Show(speaker, image, choices, showDialogue, windmillAtChoice);
            else { portrait.sprite = image; portrait.gameObject.SetActive(image != null); }
            if (choices)
            {
                dialogueText.horizontalOverflow = HorizontalWrapMode.Overflow;
                dialogueText.text = retain ? lastLine : LayoutFor(dialogueText).Wrap(step.text);
            }
            else
            {
                SetTextPages(dialogueText, step.text, step.keepTextOnOnePage);
                RememberDialogue(dialogueText.text, step.speaker, image);
            }
            choicesPanel.SetActive(choices); continueButton.gameObject.SetActive(!choices && showDialogue);
            if (dialogueAdvanceButton) dialogueAdvanceButton.interactable = !choices;
            if (choices)
            {
                choiceA.gameObject.SetActive(step.choices.Count > 0); choiceB.gameObject.SetActive(step.choices.Count > 1);
                if (choiceC) choiceC.gameObject.SetActive(step.choices.Count > 2);
                choiceLayout ??= new StoryChoiceLayout((RectTransform)choicesPanel.transform, choiceAText, choiceBText,
                    (RectTransform)choiceA.transform, (RectTransform)choiceB.transform, choiceCText, choiceC ? (RectTransform)choiceC.transform : null);
                choiceLayout.Apply(step.choices.Count > 0 ? step.choices[0].text : string.Empty,
                    step.choices.Count > 1 ? step.choices[1].text : string.Empty,
                    step.choices.Count > 2 ? step.choices[2].text : string.Empty);
            }
            bool enteredDialogue = !dialogueEntrancePlayed && showDialogue;
            if (enteredDialogue)
            {
                dialogueEntrancePlayed = true;
                if (dialogueEntrance && dialogueEntrance.IsConfigured) dialogueEntrance.Begin();
                else BeginEntrance(dialoguePanel, Vector2.down * panelSlideDistance);
            }
            if (showDialogue && !choices)
                RollQuillPrompt();
        }

        public bool TryAdvanceTextPage()
        {
            if (!pagedText || textPages == null || pageIndex + 1 >= textPages.Count) return false;
            CancelQuillPrompt();
            ShowPage(textPages[++pageIndex]);
            RollQuillPrompt();
            if (pagedText == dialogueText) lastLine = pagedText.text;
            return true;
        }

        private void TickQuillPrompt()
        {
            if (!quillPromptTarget || !quillPromptArmed) return;
            bool waitingForClick = group && group.alpha > 0f && dialoguePanel.activeInHierarchy &&
                !choicesPanel.activeInHierarchy && continueButton && continueButton.gameObject.activeInHierarchy;
            if (!waitingForClick) return;
            if (IsEntering || !IsPageRevealed) return;

            if (!quillPromptActive)
            {
                quillRestPosition = quillPromptTarget.anchoredPosition;
                quillRestRotation = quillPromptTarget.localRotation;
                quillRestScale = quillPromptTarget.localScale;
                quillRestCached = true;
                quillPromptElapsed = 0f;
                quillPromptActive = true;
            }
            if (!quillPromptActive) return;

            quillPromptElapsed += Time.unscaledDeltaTime;
            if (quillPromptClip && !quillPromptClip.empty && quillPromptClip.length > 0f)
            {
                float sampleTime = Mathf.Min(quillPromptElapsed, quillPromptClip.length);
                if (dialogueEntrance && dialogueEntrance.isActiveAndEnabled)
                    dialogueEntrance.SamplePromptClip(quillPromptClip, sampleTime);
                else quillPromptClip.SampleAnimation(quillPromptTarget.gameObject, sampleTime);
                if (quillPromptElapsed >= quillPromptClip.length) FinishQuillPrompt();
                return;
            }

            float progress = Mathf.Clamp01(quillPromptElapsed / quillPromptDuration);
            float bump = Mathf.Sin(progress * Mathf.PI);
            quillPromptTarget.anchoredPosition = quillRestPosition + Vector2.up * (bump * quillPromptBobHeight);
            if (progress >= 1f) FinishQuillPrompt();
        }

        private void FinishQuillPrompt()
        {
            quillPromptActive = false;
            quillPromptArmed = false;
            if (dialogueEntrance) dialogueEntrance.StopPromptClip();
            RestoreQuillTransform();
        }

        private void StopQuillPromptAnimation()
        {
            quillPromptActive = false;
            quillPromptElapsed = 0f;
            if (dialogueEntrance) dialogueEntrance.StopPromptClip();
            if (quillRestCached) RestoreQuillTransform();
        }

        private void CancelQuillPrompt()
        {
            quillPromptArmed = false;
            StopQuillPromptAnimation();
        }

        private void ResetQuillPrompt()
        {
            StopQuillPromptAnimation();
            quillPromptArmed = false;
            quillPromptMisses = 0;
        }

        private void RollQuillPrompt()
        {
            quillPromptArmed = false;
            quillPromptActive = false;
            quillPromptElapsed = 0f;
            if (!quillPromptTarget) return;

            bool guaranteed = quillPromptGuaranteeAfterMisses > 0 &&
                quillPromptMisses >= quillPromptGuaranteeAfterMisses;
            if (!guaranteed && UnityEngine.Random.value >= quillPromptChance)
            {
                quillPromptMisses++;
                return;
            }

            quillPromptMisses = 0;
            quillPromptArmed = true;
            if (quillRestCached) RestoreQuillTransform();
        }

        private void RestoreQuillTransform()
        {
            if (!quillPromptTarget) return;
            quillPromptTarget.anchoredPosition = quillRestPosition;
            quillPromptTarget.localRotation = quillRestRotation;
            quillPromptTarget.localScale = quillRestScale;
        }

        internal void TickSubtitle(float delta)
        {
            if (IsPageRevealed) return;
            int before = Mathf.Min(Mathf.FloorToInt(revealedCharacters), subtitleCharacters.Length);
            revealedCharacters += delta * Mathf.Max(1f, subtitleCharactersPerSecond);
            int count = Mathf.FloorToInt(revealedCharacters);
            int after = Mathf.Min(count, subtitleCharacters.Length);
            if (after > before && pagedText)
                AudioManager.TypeCharacters(pagedText.text, subtitleCharacters[before],
                    after == subtitleCharacters.Length ? pagedText.text.Length : subtitleCharacters[after], false);
            pageReveal.SetVisibleCharacters(count >= subtitleCharacters.Length ? int.MaxValue : subtitleCharacters[count]);
        }

        internal bool CompleteSubtitle()
        {
            if (IsPageRevealed) return false;
            revealedCharacters = subtitleCharacters.Length;
            pageReveal.SetVisibleCharacters(int.MaxValue);
            return true;
        }

        private void StopSubtitle()
        {
            if (pageReveal) pageReveal.SetVisibleCharacters(int.MaxValue);
            pageReveal = null;
        }

        private void ShowPage(string text)
        {
            pagedText.text = text;
            pageReveal = pagedText.GetComponent<StoryTextReveal>();
            if (!pageReveal) return;
            subtitleCharacters = StringInfo.ParseCombiningCharacters(text);
            revealedCharacters = 0f;
            pageReveal.SetVisibleCharacters(0);
        }

        private int? previousDialogueFontSize;

        private void SetTextPages(Text target, string text, bool keepOnOnePage = false)
        {
            if (target == dialogueText && previousDialogueFontSize.HasValue)
            {
                SetLayoutFontSize(target, previousDialogueFontSize.Value);
                previousDialogueFontSize = null;
            }
            pagedText = target;
            target.horizontalOverflow = HorizontalWrapMode.Overflow;
            Canvas.ForceUpdateCanvases();
            bool skySubtitle = target == skySubtitleText;
            int maxLines = skySubtitle ? 3 : 2;
            float height = Mathf.Max(1f, target.rectTransform.rect.height - 4f);
            textPages = LayoutFor(target).Paginate(text, height, maxLines, skySubtitle);
            if (keepOnOnePage && target == dialogueText && textPages.Count > 1)
            {
                int size = target.resizeTextForBestFit ? target.resizeTextMaxSize : target.fontSize;
                previousDialogueFontSize = size;
                while (textPages.Count > 1 && size > 1)
                {
                    SetLayoutFontSize(target, --size);
                    textPages = LayoutFor(target).Paginate(text, height, maxLines);
                }
            }
            pageIndex = 0;
            ShowPage(textPages.Count > 0 ? textPages[0] : string.Empty);
        }

        private static void SetLayoutFontSize(Text label, int size)
        {
            if (label.resizeTextForBestFit) label.resizeTextMaxSize = size;
            else label.fontSize = size;
        }

        private static StoryTextLayout LayoutFor(Text label)
        {
            var spacing = label.GetComponent<StoryDialogueLetterSpacing>();
            int fontSize = label.resizeTextForBestFit ? label.resizeTextMaxSize : label.fontSize;
            return new StoryTextLayout(label, fontSize, spacing ? spacing.Spacing : 0f);
        }
        public void SetPaused(bool paused) { group.alpha = paused ? 0f : 1f; group.blocksRaycasts = !paused && (blackPanel.activeSelf || dialoguePanel.activeSelf || narratorPanel.activeSelf || (skySubtitlePanel && skySubtitlePanel.activeSelf)); }
        /// <summary>装备提示与主线纸框独立，不暂停或拦截操作，内容和图标直接在预制体中修改。</summary>
        public void ShowEquipmentNotice() => ShowEquipmentNotice(GameItemId.Rocinante);
        public void ShowEquipmentNotice(GameItemId item)
        {
            if (!equipmentNotice) return;
            Sprite icon;
            string text;
            switch (item)
            {
                case GameItemId.Cardboard: icon = cardboardNoticeSprite; text = "获得能力：【硬纸板】"; break;
                case GameItemId.JumpKey: icon = jumpKeyNoticeSprite; text = "获得能力：【跳跃键】"; break;
                case GameItemId.Rocinante: icon = rocinanteNoticeSprite; text = "获得装备：【驽骍难得】"; break;
                default: return;
            }
            if (equipmentNoticeText) equipmentNoticeText.text = text;
            if (equipmentNoticeIcon)
            {
                equipmentNoticeIcon.sprite = icon;
                equipmentNoticeIcon.preserveAspect = true;
                equipmentNoticeIcon.enabled = icon;
            }
            equipmentRemaining = equipmentNoticeSeconds;
            equipmentNotice.SetActive(true);
        }
        public void ClearEquipmentNotice()
        { equipmentRemaining = 0f; if (equipmentNotice) equipmentNotice.SetActive(false); }
        public void SetResetHint(bool visible)
        {
            if (!resetHint) return;
            resetHint.gameObject.SetActive(visible);
            if (visible) resetHint.transform.SetAsLastSibling();
        }
        public void FadeBlack(float alpha)
        { blackPanel.SetActive(true); blackText.text = string.Empty; blackGroup.alpha = alpha; }
        private void TickEnding()
        {
            if (!endingActive || group.alpha <= 0f) return;
            endingElapsed += Time.unscaledDeltaTime;
            float fade = endingFadeSeconds <= 0f ? 1f : Mathf.Clamp01(endingElapsed / endingFadeSeconds);
            blackGroup.alpha = Mathf.SmoothStep(0f, 1f, fade);
            var title = endingTitleText ? endingTitleText : blackText;
            float titleTime = Mathf.Max(0f, endingElapsed - endingFadeSeconds);
            float titleFade = endingTitleFadeSeconds <= 0f ? (endingElapsed >= endingFadeSeconds ? 1f : 0f) : Mathf.Clamp01(titleTime / endingTitleFadeSeconds);
            var color = title.color; color.a = Mathf.SmoothStep(0f, 1f, titleFade); title.color = color;
        }
        public void ShowEnding(Sprite image, string title = "To Be Continued")
        {
            Hide(); blackPanel.SetActive(true); blackText.text = string.Empty;
            var label = endingTitleText ? endingTitleText : blackText;
            label.text = title; label.gameObject.SetActive(true);
            label.color = new Color(1f, 1f, 1f, 0f);
            endingElapsed = 0f; endingActive = true; group.alpha = 1f;
            blackContinueButton.gameObject.SetActive(false);
            blackGroup.alpha = 0f;
            group.blocksRaycasts = true;
            if (image != null) { endingImage.sprite = image; endingImage.gameObject.SetActive(true); }
        }
    }
}
