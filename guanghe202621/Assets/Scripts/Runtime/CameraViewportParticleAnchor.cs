using UnityEngine;

namespace LevelKit
{
    /// <summary>Keeps a camera-child particle effect at a stable screen position.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ParticleSystem))]
    public sealed class CameraViewportParticleAnchor : MonoBehaviour
    {
        [SerializeField] private Camera targetCamera;
        [SerializeField, Range(0f, 1f)] private float viewportX = .18f;
        [SerializeField, Range(0f, 1f)] private float viewportY = .82f;

        private float localZ;

        private void Awake()
        {
            if (!targetCamera) targetCamera = GetComponentInParent<Camera>();
            localZ = transform.localPosition.z;
        }

        private void LateUpdate()
        {
            if (!targetCamera || !targetCamera.orthographic) return;

            float halfHeight = targetCamera.orthographicSize;
            float halfWidth = halfHeight * targetCamera.aspect;
            transform.localPosition = new Vector3(
                (viewportX - .5f) * 2f * halfWidth,
                (viewportY - .5f) * 2f * halfHeight,
                localZ);
        }
    }
}
