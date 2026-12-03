using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(Image))]
public class ImageAlphaRaycastFilter : MonoBehaviour, ICanvasRaycastFilter
{
    [Range(0f, 1f)]
    [SerializeField] private float threshold = 0.15f;
    [SerializeField, InspectorName("按钮有效轮廓（图片内比例，空为全部不透明区域）")]
    private Vector2[] hitOutline;

    private void Awake()
    {
        GetComponent<Image>().alphaHitTestMinimumThreshold = threshold;
    }

    public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
    {
        if (!isActiveAndEnabled || hitOutline == null || hitOutline.Length < 3) return true;
        var rect = (RectTransform)transform;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, screenPoint, eventCamera, out Vector2 local)) return false;
        Rect area = rect.rect;
        if (area.width <= 0f || area.height <= 0f) return false;
        Vector2 point = new Vector2((local.x - area.xMin) / area.width, (local.y - area.yMin) / area.height);
        bool inside = false;
        for (int current = 0, previous = hitOutline.Length - 1; current < hitOutline.Length; previous = current++)
        {
            Vector2 a = hitOutline[current], b = hitOutline[previous];
            if ((a.y > point.y) != (b.y > point.y) &&
                point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                inside = !inside;
        }
        return inside;
    }
}
