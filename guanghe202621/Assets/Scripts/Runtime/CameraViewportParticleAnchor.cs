using UnityEngine;

namespace LevelKit
{
    /// <summary>Keeps a camera-child particle effect at a stable screen position.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ParticleSystem))]
    public sealed class CameraViewportParticleAnchor : MonoBehaviour
    {
        [SerializeField] private Camera targetCamera;
        [SerializeField, Range(-0.25f, 1.25f)] private float viewportX = -.08f;
        [SerializeField, Range(-0.25f, 1.25f)] private float viewportY = 1.08f;

        private float localZ;

        public static void EnsureFor(Camera camera, float viewportX = -.08f, float viewportY = 1.08f)
        {
            if (!camera) return;
            foreach (var particles in camera.GetComponentsInChildren<ParticleSystem>(true))
            {
                var anchor = particles.GetComponent<CameraViewportParticleAnchor>();
                if (!anchor)
                {
                    anchor = particles.gameObject.AddComponent<CameraViewportParticleAnchor>();
                    anchor.Configure(camera, viewportX, viewportY);
                }
                else anchor.Bind(camera);
            }
        }

        public void Configure(Camera camera, float x, float y)
        {
            viewportX = x;
            viewportY = y;
            Bind(camera);
        }

        public void Bind(Camera camera)
        {
            targetCamera = camera;
            var main = GetComponent<ParticleSystem>().main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            ApplyPosition();
        }

        private void Awake()
        {
            if (!targetCamera) targetCamera = GetComponentInParent<Camera>();
            localZ = transform.localPosition.z;
        }

        private void LateUpdate()
        {
            if (!targetCamera || !targetCamera.orthographic) return;
            ApplyPosition();
        }

        private void ApplyPosition()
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
