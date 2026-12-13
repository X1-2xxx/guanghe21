using System.Collections.Generic;
using UnityEngine;

namespace LevelKit
{
    [DisallowMultipleComponent, RequireComponent(typeof(Rigidbody2D), typeof(BlockBoundary))]
    [AddComponentMenu("Level Kit/Manipulable Block")]
    public sealed class ManipulableBlock : MonoBehaviour
    {
        internal static readonly HashSet<ManipulableBlock> ActiveBlocks = new HashSet<ManipulableBlock>();

        [SerializeField, Min(0f), Tooltip("已有跳跃能力时，从此物块起跳或跳上它可额外容许的高度（格）。")]
        private float jumpAllowance;
        [SerializeField, InspectorName("手动归位时保留物块位置")]
        private bool preserveOnManualReset;
        internal float JumpAllowance => Mathf.Max(0f, jumpAllowance);

        private Rigidbody2D body;
        private Vector2 initialPosition;
        private float initialRotation;
        private float nextImpactSound;
        internal BlockBoundary Boundary { get; private set; }
        internal Vector2 InitialPosition => initialPosition;
        internal float InitialRotation => initialRotation;
        internal bool PreserveOnManualReset => preserveOnManualReset;

        public Rigidbody2D Body => body ? body : body = GetComponent<Rigidbody2D>();
        public bool CanBeGrabbed => !TryGetComponent<HotelBounceBlock>(out var bounce) || bounce.Kind != HotelBounceBlock.BlockKind.Bed;

        private void Awake()
        {
            if (!TryGetComponent<BlockBoundary>(out var boundary))
                boundary = gameObject.AddComponent<BlockBoundary>();
            Boundary = boundary;
            RestoreSpawnPose(Body.position, Body.rotation);
        }

        internal void RestoreSpawnPose(Vector2 position, float rotation)
        {
            initialPosition = Boundary.ResolveSpawn(position);
            initialRotation = rotation;
            Boundary.SetOrigin(new Vector3(initialPosition.x, initialPosition.y, transform.position.z));
        }

        private void OnEnable() => ActiveBlocks.Add(this);
        private void OnDisable() => ActiveBlocks.Remove(this);

        private void OnCollisionEnter2D(Collision2D collision)
        {
            if (GameStateManager.Current != GameState.Playing || Time.timeScale <= 0f ||
                Body.bodyType != RigidbodyType2D.Dynamic || Time.time < nextImpactSound ||
                collision.relativeVelocity.sqrMagnitude < 1.44f) return;
            // Player landing and spring feedback have their own sounds.
            if (collision.collider.GetComponentInParent<PlayerActionController>()) return;
            // Check both sides before choosing which body reports the impact.
            if ((TryGetComponent<DominoTree>(out var tree) && tree.SuppressImpactSound) ||
                (collision.rigidbody && collision.rigidbody.TryGetComponent<DominoTree>(out var otherTree) &&
                 otherTree.SuppressImpactSound)) return;
            // A block pair reports the same impact twice; let one body emit it.
            var other = collision.rigidbody ? collision.rigidbody.GetComponent<ManipulableBlock>() : null;
            if (other && other.isActiveAndEnabled && collision.rigidbody.bodyType == RigidbodyType2D.Dynamic &&
                GetEntityId().GetHashCode() > other.GetEntityId().GetHashCode()) return;
            nextImpactSound = Time.time + .2f;
            GameEventCenter.RequestSfx(GameplaySfx.PhysicsBlockImpact);
        }

        internal void RestoreInitialPose()
        {
            if (TryGetComponent<DominoTree>(out var tree) && tree.IsLoose)
            {
                tree.LandLoose();
                return;
            }
            var current = Body;
            current.linearVelocity = Vector2.zero;
            current.angularVelocity = 0f;
            current.position = initialPosition;
            current.rotation = initialRotation;
            current.WakeUp();
        }
    }
}
