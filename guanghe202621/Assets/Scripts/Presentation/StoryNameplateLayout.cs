using UnityEngine;
using UnityEngine.UI;

namespace GamePresentation
{
    /// <summary>姓名牌保留美术设置的左边位置和最小宽度，按实际字体向右扩展。</summary>
    internal sealed class StoryNameplateLayout
    {
        private const float TextMargin = 6f;
        private readonly Text label;
        private readonly RectTransform plate;
        private readonly float originalLeft, originalRight;
        private readonly bool originalBestFit;
        private readonly int originalMinimumSize;
        private readonly TextGenerator generator = new TextGenerator();

        public StoryNameplateLayout(Text label)
        {
            this.label = label;
            plate = label ? label.rectTransform.parent as RectTransform : null;
            if (!plate) return;
            originalLeft = plate.offsetMin.x;
            originalRight = plate.offsetMax.x;
            originalBestFit = label.resizeTextForBestFit;
            originalMinimumSize = label.resizeTextMinSize;
        }

        public void Refresh()
        {
            if (!label || !plate || plate.parent is not RectTransform parent || parent.rect.width <= 0f) return;
            var textRect = label.rectTransform;
            float textFraction = textRect.anchorMax.x - textRect.anchorMin.x;
            if (textFraction <= 0f || !label.font) return;

            var settings = label.GetGenerationSettings(Vector2.zero);
            settings.resizeTextForBestFit = false;
            settings.horizontalOverflow = HorizontalWrapMode.Overflow;
            settings.verticalOverflow = VerticalWrapMode.Overflow;
            if (label.font.dynamic) settings.fontSize = originalBestFit ? label.resizeTextMaxSize : label.fontSize;
            float textWidth = generator.GetPreferredWidth(label.text, settings) / Mathf.Max(.01f, label.pixelsPerUnit);
            float required = (textWidth + TextMargin - textRect.sizeDelta.x) / textFraction;
            float anchorSpan = parent.rect.width * (plate.anchorMax.x - plate.anchorMin.x);
            float minimum = anchorSpan + originalRight - originalLeft;
            float left = parent.rect.xMin + parent.rect.width * plate.anchorMin.x + originalLeft;
            float available = Mathf.Max(minimum, parent.rect.xMax - left);
            float width = Mathf.Clamp(Mathf.Ceil(required), minimum, available);

            // 只改变右边界；短名字会恢复原宽度，字号与纸框的上下位置沿用预制体。
            var min = plate.offsetMin;
            var max = plate.offsetMax;
            min.x = originalLeft;
            max.x = originalLeft + width - anchorSpan;
            plate.offsetMin = min;
            plate.offsetMax = max;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            bool constrained = required > available;
            label.resizeTextForBestFit = originalBestFit || constrained;
            label.resizeTextMinSize = constrained ? 1 : originalMinimumSize;
        }
    }
}
