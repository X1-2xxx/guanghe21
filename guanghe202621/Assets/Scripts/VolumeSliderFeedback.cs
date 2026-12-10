using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent, RequireComponent(typeof(Slider))]
public sealed class VolumeSliderFeedback : MonoBehaviour, IDragHandler, IEndDragHandler, IPointerDownHandler, IPointerUpHandler
{
    private Slider slider;
    private AudioManager audioManager;
    private int? dragPointer;
    private int pressFrame = -1, dragFrame = -1;
    private float previousPosition;

    internal void Bind(AudioManager audio)
    {
        StopDrag();
        slider = GetComponent<Slider>();
        audioManager = audio;
        previousPosition = slider.normalizedValue;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left && !dragPointer.HasValue)
            pressFrame = Time.frameCount;
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (!audioManager || !slider.IsInteractable() ||
            eventData.button != PointerEventData.InputButton.Left) return;
        dragPointer ??= eventData.pointerId;
        if (dragPointer == eventData.pointerId) dragFrame = Time.frameCount;
    }

    private void LateUpdate()
    {
        if (!audioManager) return;
        // Read the slider after the UI has applied its value. A press on the track can change it without dragging.
        float position = slider.normalizedValue;
        bool moved = position != previousPosition;
        previousPosition = position;
        if (dragPointer.HasValue)
        {
            bool moving = moved && dragFrame == Time.frameCount && pressFrame != Time.frameCount;
            audioManager.SetVolumeDragMoving(this, moving);
        }
    }

    public void OnEndDrag(PointerEventData eventData) => EndPointer(eventData);
    public void OnPointerUp(PointerEventData eventData) => EndPointer(eventData);
    private void OnDisable() => StopDrag();
    private void OnApplicationFocus(bool focused)
    {
        if (!focused) StopDrag();
    }

    private void EndPointer(PointerEventData eventData)
    {
        if (dragPointer == eventData.pointerId && eventData.button == PointerEventData.InputButton.Left)
            StopDrag();
    }

    private void StopDrag()
    {
        if (!dragPointer.HasValue) return;
        dragPointer = null;
        if (audioManager) audioManager.StopVolumeDrag(this);
    }
}
