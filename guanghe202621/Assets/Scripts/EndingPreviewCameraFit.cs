using UnityEngine;

/// <summary>Keeps the ending preview at 16:9 and fits the complete Spine canvas.</summary>
[ExecuteAlways]
[RequireComponent(typeof(Camera))]
[DisallowMultipleComponent]
public sealed class EndingPreviewCameraFit : MonoBehaviour
{
    [SerializeField] private Vector2 canvasCenter = new Vector2(-0.5829f, 10.8f);
    [SerializeField, Min(0.01f)] private Vector2 canvasSize = new Vector2(38.42f, 21.62f);
    [SerializeField, Min(1f)] private float referenceAspect = 16f / 9f;

    private Camera targetCamera;

    private void OnEnable() => Fit();
    private void OnValidate() => Fit();
    private void LateUpdate() => Fit();

    private void Fit()
    {
        if (!targetCamera) targetCamera = GetComponent<Camera>();
        if (!targetCamera || !targetCamera.orthographic) return;

        targetCamera.clearFlags = CameraClearFlags.SolidColor;
        targetCamera.backgroundColor = Color.black;

        float outputWidth;
        float outputHeight;
        if (targetCamera.targetTexture)
        {
            outputWidth = targetCamera.targetTexture.width;
            outputHeight = targetCamera.targetTexture.height;
        }
        else if (Application.isPlaying)
        {
            outputWidth = Screen.width;
            outputHeight = Screen.height;
        }
        else
        {
            Rect currentRect = targetCamera.rect;
            outputWidth = targetCamera.pixelWidth / Mathf.Max(0.0001f, currentRect.width);
            outputHeight = targetCamera.pixelHeight / Mathf.Max(0.0001f, currentRect.height);
        }

        float outputAspect = outputHeight > 0f ? outputWidth / outputHeight : referenceAspect;
        if (outputAspect > referenceAspect)
        {
            float width = referenceAspect / outputAspect;
            targetCamera.rect = new Rect((1f - width) * 0.5f, 0f, width, 1f);
        }
        else
        {
            float height = outputAspect / referenceAspect;
            targetCamera.rect = new Rect(0f, (1f - height) * 0.5f, 1f, height);
        }

        float halfHeightForCanvas = canvasSize.y * 0.5f;
        float halfHeightForWidth = canvasSize.x / (2f * referenceAspect);
        targetCamera.orthographicSize = Mathf.Max(halfHeightForCanvas, halfHeightForWidth);

        Vector3 position = transform.position;
        position.x = canvasCenter.x;
        position.y = canvasCenter.y;
        transform.position = position;
    }
}
