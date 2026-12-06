using UnityEngine;

namespace GamePresentation
{
    public sealed partial class StoryPanelView
    {
        public void ShowEndingSlide(Sprite image, string caption, bool autoAdvance)
        {
            Hide();
            group.alpha = 1f; group.blocksRaycasts = true;
            blackPanel.SetActive(true); blackGroup.alpha = 1f; blackText.text = string.Empty;
            if (endingCaptionBackground) endingCaptionBackground.SetActive(true);
            blackContinueButton.gameObject.SetActive(!autoAdvance);
            if (endingImage)
            {
                endingImage.sprite = image;
                endingImage.preserveAspect = true;
                endingImage.gameObject.SetActive(image);
            }
            var label = endingCaptionText ? endingCaptionText : blackText;
            label.gameObject.SetActive(true);
            SetTextPages(label, caption);
        }

        public void SetEndingCredits(string text)
        {
            if (!endingCreditsText) return;
            endingCreditsText.text = text ?? string.Empty;
            endingCreditsText.gameObject.SetActive(!string.IsNullOrWhiteSpace(text));
        }
    }
}
