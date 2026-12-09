using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent, RequireComponent(typeof(Slider))]
public sealed class VolumeSliderFeedback : MonoBehaviour, IBeginDragHandler, IEndDragHandler, IPointerUpHandler
{
    private Slider slider;
    private AudioManager audioManager;
    private int? dragPointer;

    internal void Bind(AudioManager audio)
    {
        StopDrag();
        slider = GetComponent<Slider>();
        audioManager = audio;
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (!audioManager || !slider.IsInteractable() || dragPointer.HasValue ||
            eventData.button != PointerEventData.InputButton.Left) return;
        dragPointer = eventData.pointerId;
        audioManager.StartVolumeDrag(this);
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
