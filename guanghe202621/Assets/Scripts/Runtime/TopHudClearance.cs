using UnityEngine;

namespace LevelKit
{
    /// <summary>按 TURN 的实际屏幕边界下移提示，兼容不同画布缩放和美术尺寸。</summary>
    [DefaultExecutionOrder(250), DisallowMultipleComponent, RequireComponent(typeof(RectTransform))]
    public sealed class TopHudClearance : MonoBehaviour
    {
        [SerializeField, Min(0f), InspectorName("与 TURN 的间距")] private float gap = 16f;
        [SerializeField, InspectorName("同时显示时需要避让的上方内容")] private RectTransform upperContent;
        [SerializeField, HideInInspector] private bool anchorsSaved;
        [SerializeField, HideInInspector] private Vector2 originalMin, originalMax;
        private RectTransform rect;
        private Canvas canvas;
        private readonly Vector3[] contentCorners = new Vector3[4];

        private void OnEnable()
        {
            rect = (RectTransform)transform;
            canvas = GetComponentInParent<Canvas>();
            if (canvas) canvas = canvas.rootCanvas;
            if (!anchorsSaved)
            {
                originalMin = rect.anchorMin;
                originalMax = rect.anchorMax;
                anchorsSaved = true;
            }
            Refresh();
        }

        private void LateUpdate() => Refresh();

        private void Refresh()
        {
            float shift = 0f;
            var parent = rect.parent as RectTransform;
            if (parent && parent.rect.height > 0f)
            {
                Camera camera = !canvas || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                float top = originalMax.y;
                if (ActionModeLabel.TryGetScreenBottom(out Vector2 hudBottom) &&
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, hudBottom, camera, out Vector2 local))
                    top = Mathf.Min(top, (local.y - parent.rect.yMin - gap) / parent.rect.height);
                if (upperContent && upperContent != rect && upperContent.gameObject.activeInHierarchy)
                {
                    // 先更新只避让 TURN 的上层字幕，保证选项本帧就能获得正确边界。
                    var upperClearance = upperContent.GetComponent<TopHudClearance>();
                    if (upperClearance && !upperClearance.upperContent) upperClearance.Refresh();
                    var upperCanvas = upperContent.GetComponentInParent<Canvas>();
                    if (upperCanvas) upperCanvas = upperCanvas.rootCanvas;
                    Camera upperCamera = !upperCanvas || upperCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : upperCanvas.worldCamera;
                    upperContent.GetWorldCorners(contentCorners);
                    foreach (Vector3 corner in contentCorners)
                    {
                        Vector2 screen = RectTransformUtility.WorldToScreenPoint(upperCamera, corner);
                        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, camera, out local))
                            top = Mathf.Min(top, (local.y - parent.rect.yMin - gap) / parent.rect.height);
                    }
                }
                shift = Mathf.Clamp(top - originalMax.y, -originalMin.y, 0f);
            }
            Vector2 minimum = originalMin + Vector2.up * shift;
            Vector2 maximum = originalMax + Vector2.up * shift;
            if (rect.anchorMin != minimum) rect.anchorMin = minimum;
            if (rect.anchorMax != maximum) rect.anchorMax = maximum;
        }
    }
}
