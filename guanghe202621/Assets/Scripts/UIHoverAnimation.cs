using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>鼠标悬浮时正向播放，移出时从当前进度反向回到起始姿态。</summary>
[DisallowMultipleComponent]
public sealed class UIHoverAnimation : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [SerializeField] private AnimationClip hoverClip;
    [SerializeField] private Transform animationRoot;
    private float progress;
    private bool hovered;

    private void OnEnable()
    {
        hovered = false;
        progress = 0f;
        Sample(0f);
    }

    private void OnDisable()
    {
        hovered = false;
        progress = 0f;
        Sample(0f);
    }

    public void OnPointerEnter(PointerEventData eventData) => hovered = true;
    public void OnPointerExit(PointerEventData eventData) => hovered = false;

    private void LateUpdate()
    {
        if (!hoverClip || hoverClip.empty || hoverClip.length <= 0f) return;
        float target = hovered ? 1f : 0f;
        progress = Mathf.MoveTowards(progress, target, Time.unscaledDeltaTime / hoverClip.length);
        Sample(progress);
    }

    private void Sample(float normalizedTime)
    {
        if (hoverClip && !hoverClip.empty)
            hoverClip.SampleAnimation(animationRoot ? animationRoot.gameObject : gameObject,
                normalizedTime * hoverClip.length);
    }
}
