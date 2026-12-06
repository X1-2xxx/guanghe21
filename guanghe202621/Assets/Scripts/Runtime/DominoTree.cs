using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

namespace LevelKit
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider2D), typeof(ManipulableBlock), typeof(HingedBlock))]
    public sealed class DominoTree : MonoBehaviour, IBreakable
    {
        [SerializeField] private PlayerActionController player;
        [SerializeField] private BlockManipulation manipulation;
        [SerializeField, FormerlySerializedAs("cutSurfaceY")] private float groundY;
        [SerializeField, Min(0f)] private float forwardTravel;
        [SerializeField] private float resetBeforeX;
        [SerializeField, Min(30f)] private float fallDegreesPerSecond = 120f;
        [SerializeField, FormerlySerializedAs("cutReach"), Min(.1f)] private float pushHeight = 1.3f;
        [SerializeField, Range(0f, 30f)] private float rootedTurn = 8f;
        [SerializeField, Range(0f, 90f)] private float looseTurn = 35f;

        private enum Phase { Standing, Falling, Loose }
        private Phase phase;
        private Rigidbody2D body;
        private BoxCollider2D trunk;
        private HingedBlock pivot;
        private HingeJoint2D hinge;
        private Vector2 standingPosition;
        private Vector2 groundOffset;
        private Vector2 fallOrigin;
        private float upright;
        private bool reachedHorizontal;
        private readonly List<Collider2D> hits = new List<Collider2D>(8);
        private ContactFilter2D solids;

        internal bool IsLoose => phase == Phase.Loose;
        internal bool IsHorizontalBridgeLog => IsLoose && Mathf.Abs(Mathf.DeltaAngle(body.rotation, Horizontal)) <= 5f;
        private bool CanTopple => phase == Phase.Standing && isActiveAndEnabled;
        private float Horizontal => upright - 90f;

        private void Awake()
        {
            body = GetComponent<Rigidbody2D>();
            trunk = GetComponent<BoxCollider2D>();
            pivot = GetComponent<HingedBlock>();
            hinge = GetComponent<HingeJoint2D>();
            standingPosition = transform.position;
            upright = transform.eulerAngles.z;
            groundOffset = transform.InverseTransformPoint(new Vector3(standingPosition.x, groundY, transform.position.z));

            solids = new ContactFilter2D { useTriggers = false };
            solids.SetLayerMask(Physics2D.GetLayerCollisionMask(gameObject.layer));
        }

        private void OnEnable()
        {
            if (player) player.ReturnedToCheckpoint += ResetOnReturn;
        }

        private void OnDisable()
        {
            if (player) player.ReturnedToCheckpoint -= ResetOnReturn;
        }

        public bool TryBreak(PlayerActionController attacker, Vector2 hitPoint, Vector2 direction)
        {
            if (!CanTopple || !attacker || !attacker.BreakEnabled || Mathf.Abs(direction.x) < .5f ||
                hitPoint.y < groundY - .2f || hitPoint.y > groundY + pushHeight) return false;

            BeginFall();
            attacker.StopForPresentation();
            return true;
        }

        private void BeginFall()
        {
            phase = Phase.Falling;
            reachedHorizontal = false;
            if (manipulation) manipulation.RemoveBlockConnections(body);
            pivot.enabled = false;
            hinge.enabled = false;
            fallOrigin = body.position + Rotate(groundOffset, body.rotation);
            fallOrigin.y = groundY;
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
            body.bodyType = RigidbodyType2D.Kinematic;
        }

        private void FixedUpdate()
        {
            if (phase != Phase.Falling || GameStateManager.Current != GameState.Playing) return;
            if (reachedHorizontal)
            {
                phase = Phase.Loose;
                LandLoose();
                return;
            }

            float angle = Mathf.MoveTowardsAngle(body.rotation, Horizontal, fallDegreesPerSecond * Time.fixedDeltaTime);
            var nextPosition = PositionAtAngle(angle);
            // Allow a small gap at the falling tip only. Keep the physical bridge collider unchanged.
            const float tipTolerance = 0.08f;
            var reach = Vector2.up * tipTolerance;
            var plannedCenter = nextPosition + Rotate(trunk.offset + reach * .5f, angle);
            hits.Clear();
            gameObject.scene.GetPhysicsScene2D().OverlapBox(plannedCenter, trunk.size + reach, angle, solids, hits);
            bool toppledSibling = false;
            foreach (var hit in hits)
            {
                var otherBody = hit.attachedRigidbody;
                if (!otherBody || otherBody == body || !otherBody.TryGetComponent<DominoTree>(out var other) ||
                    !other.CanTopple || other.transform.parent != transform.parent) continue;
                other.BeginFall();
                toppledSibling = true;
            }
            // 一次连锁只上报一次；气泡冷却与是否重复由台词配置控制。
            if (toppledSibling)
                GamePresentation.PresentationEvents.Report(GamePresentation.PlayEvent.DominoToppled,
                    player ? player : (Component)this, this);

            body.MovePosition(nextPosition);
            body.MoveRotation(angle);
            reachedHorizontal = Mathf.Abs(Mathf.DeltaAngle(angle, Horizontal)) < .01f;
        }

        private Vector2 PositionAtAngle(float angle)
        {
            float tip = Mathf.Abs(Mathf.DeltaAngle(upright, angle)) / 90f;
            float rise = Mathf.Sin(tip * Mathf.PI * .5f) * trunk.size.x * .5f;
            float slide = Mathf.SmoothStep(0f, forwardTravel, Mathf.InverseLerp(.6f, 1f, tip));
            return fallOrigin + new Vector2(slide, rise) - Rotate(groundOffset, angle);
        }

        private static Vector2 Rotate(Vector2 offset, float angle) =>
            Quaternion.Euler(0f, 0f, angle) * offset;

        internal float ClampGrabAngle(float target, bool rooted)
        {
            float center = rooted ? upright : Horizontal;
            float range = rooted ? rootedTurn : looseTurn;
            return center + Mathf.Clamp(Mathf.DeltaAngle(center, target), -range, range);
        }

        internal void LandLoose()
        {
            body.position = PositionAtAngle(Horizontal);
            body.rotation = Horizontal;
            body.bodyType = RigidbodyType2D.Dynamic;
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
            body.WakeUp();
        }

        private void ResetOnReturn(Vector2 destination)
        {
            if (destination.x > resetBeforeX) return;
            if (manipulation) manipulation.RemoveBlockConnections(body);
            phase = Phase.Standing;
            reachedHorizontal = false;
            body.bodyType = RigidbodyType2D.Dynamic;
            body.position = standingPosition;
            body.rotation = upright;
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
            hinge.enabled = true;
            pivot.enabled = true;
            pivot.HoldCurrentAngle();
            body.WakeUp();
        }
    }
}
