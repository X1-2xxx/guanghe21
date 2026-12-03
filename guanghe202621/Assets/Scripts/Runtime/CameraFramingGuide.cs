using UnityEngine;

namespace LevelKit
{
    [DisallowMultipleComponent]
    public sealed class CameraFramingGuide : MonoBehaviour
    {
#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            if (Application.isPlaying)
                return;

            Vector3 center = transform.position;
            center.z = 0f;
            Color previousColor = Gizmos.color;
            Gizmos.color = new Color(0.25f, 0.85f, 1f, 0.9f);
            Gizmos.DrawWireCube(center, new Vector3(16f, 9f, 0f));
            Gizmos.color = previousColor;
        }
#endif
    }
}
