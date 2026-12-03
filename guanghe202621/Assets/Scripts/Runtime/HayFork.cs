using UnityEngine;

namespace LevelKit
{
    [DisallowMultipleComponent, RequireComponent(typeof(ManipulableBlock))]
    [AddComponentMenu("Level Kit/Hay Fork")]
    public sealed class HayFork : MonoBehaviour
    {
        [SerializeField, Range(.05f, 1f)] private float tapeStiffnessScale = .36f;
        [SerializeField, Range(.05f, 1f)] private float tapeDampingScale = .5f;

        internal float TapeStiffnessScale => tapeStiffnessScale;
        internal float TapeDampingScale => tapeDampingScale;
    }
}
