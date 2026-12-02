using System;
using System.Collections;
using UnityEngine;

public class StartMenuController : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private float blendTime = 0.08f;
    [Header("三个按钮与手部提示（跟随当前预制体布局）")]
    [SerializeField, InspectorName("手部小圆球")] private RectTransform hand;
    [SerializeField, InspectorName("启程按钮")] private RectTransform startButton;
    [SerializeField, InspectorName("存档按钮")] private RectTransform saveButton;
    [SerializeField, InspectorName("回家按钮")] private RectTransform homeButton;
    [SerializeField, Min(0f), InspectorName("手部移动秒数")] private float handMoveSeconds = .16f;
    [SerializeField, InspectorName("启程提示点（按钮内比例）")] private Vector2 startHandAnchor = new Vector2(.14f, .34f);
    [SerializeField, InspectorName("存档提示点（按钮内比例）")] private Vector2 saveHandAnchor = new Vector2(.27f, .51f);
    [SerializeField, InspectorName("回家提示点（按钮内比例）")] private Vector2 homeHandAnchor = new Vector2(.28f, .58f);

    private bool isLocked;
    private int selectedOption;
    private Vector3 handPosition, handVelocity;
    private bool handReady;

    // Return-to-menu and disabling a panel must release the previous click animation.
    private void OnEnable()
    {
        isLocked = false;
        selectedOption = 0;
        handReady = false;
        if (animator == null) return;
        animator.updateMode = AnimatorUpdateMode.UnscaledTime;
        if (animator.isInitialized) animator.Play("StartPose", 0, 0f);
    }

    private void OnDisable()
    {
        StopAllCoroutines();
        isLocked = false;
        handReady = false;
    }

    private void Start()
    {
        if (animator == null)
        {
            Debug.LogError("StartMenuController has no Animator assigned.", this);
            enabled = false;
            return;
        }

        animator.updateMode = AnimatorUpdateMode.UnscaledTime;
        animator.Play("StartPose", 0, 0f);
    }

    public void SelectStart()
    {
        if (isLocked || selectedOption == 0)
            return;

        selectedOption = 0;
        if (!hand && animator) animator.CrossFadeInFixedTime("MoveToStart", blendTime, 0, 0f);
    }

    public void SelectHome()
    {
        if (isLocked || selectedOption == 1)
            return;

        selectedOption = 1;
        if (!hand && animator) animator.CrossFadeInFixedTime("MoveToHome", blendTime, 0, 0f);
    }

    public void SelectSave()
    {
        if (!isLocked) selectedOption = 2;
    }

    private void LateUpdate()
    {
        if (!hand || !hand.parent) return;
        RectTransform target = selectedOption == 2 ? saveButton : selectedOption == 1 ? homeButton : startButton;
        if (!target) return;
        Vector2 anchor = selectedOption == 2 ? saveHandAnchor : selectedOption == 1 ? homeHandAnchor : startHandAnchor;
        Rect area = target.rect;
        Vector3 point = target.TransformPoint(new Vector3(
            Mathf.LerpUnclamped(area.xMin, area.xMax, anchor.x),
            Mathf.LerpUnclamped(area.yMin, area.yMax, anchor.y), 0f));
        Vector3 destination = hand.parent.InverseTransformPoint(point);
        // 单独保存过渡位置，避免旧 Animator 每帧写回手部坐标而停在两个按钮之间。
        if (!handReady || handMoveSeconds <= 0f)
        {
            handPosition = destination; handVelocity = Vector3.zero; handReady = true;
        }
        else handPosition = Vector3.SmoothDamp(handPosition, destination, ref handVelocity,
            handMoveSeconds, Mathf.Infinity, Time.unscaledDeltaTime);
        hand.localPosition = handPosition;
    }

    public void PlayStartThen(Action onComplete)
    {
        PlayPressThen("PressStart", onComplete);
    }

    public void PlayExitThen(Action onComplete)
    {
        PlayPressThen("PressHome", onComplete);
    }

    public void CancelPress()
    {
        isLocked = false;
        selectedOption = 0;

        if (animator != null)
            animator.CrossFadeInFixedTime("StartPose", blendTime, 0, 0f);
    }

    private void PlayPressThen(string animationName, Action onComplete)
    {
        if (isLocked)
            return;

        if (animator == null)
        {
            Debug.LogError("StartMenuController has no Animator assigned.", this);
            return;
        }

        isLocked = true;
        StartCoroutine(PlayPressAnimation(animationName, onComplete));
    }

    private IEnumerator PlayPressAnimation(string animationName, Action onComplete)
    {
        const int layer = 0;
        int targetStateHash = Animator.StringToHash(animationName);

        animator.CrossFadeInFixedTime(animationName, blendTime, layer, 0f);
        yield return null;

        float stateEntryDeadline = Time.unscaledTime + 2f;
        while (animator.GetCurrentAnimatorStateInfo(layer).shortNameHash != targetStateHash ||
               animator.IsInTransition(layer))
        {
            if (Time.unscaledTime >= stateEntryDeadline)
            {
                Debug.LogError("Animator did not enter state: " + animationName, this);
                isLocked = false;
                yield break;
            }

            yield return null;
        }

        while (animator.GetCurrentAnimatorStateInfo(layer).shortNameHash == targetStateHash &&
               animator.GetCurrentAnimatorStateInfo(layer).normalizedTime < 1f)
        {
            yield return null;
        }

        onComplete?.Invoke();
    }
}
