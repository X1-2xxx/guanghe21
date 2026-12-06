using GamePresentation;
using UnityEngine;

namespace LevelKit
{
    /// <summary>只观察叠块接触、实际拖拽与高空飞起，不施力、不限制输入。</summary>
    [DefaultExecutionOrder(150), DisallowMultipleComponent, RequireComponent(typeof(PlayerActionController))]
    public sealed class StackLaunchObserver : MonoBehaviour
    {
        [SerializeField, Min(0f), InspectorName("确认弹射所需离地高度")] private float minimumRise = 2.5f;
        [SerializeField, Min(0f), InspectorName("确认起飞的竖直速度")] private float minimumTakeoffSpeed = 5.5f;
        private readonly ContactPoint2D[] actorContacts = new ContactPoint2D[24];
        private readonly ContactPoint2D[] stackContacts = new ContactPoint2D[24];
        private PlayerActionController player;
        private Rigidbody2D body, lastLower;
        private CapsuleCollider2D capsule;
        private BlockManipulation controls;
        private Vector2 lowerVelocity;
        private float armedUntil, groundFeet, candidateUntil;
        private bool airborneCandidate;

        public static void Ensure(PlayerActionController target)
        {
            if (target && !target.GetComponent<StackLaunchObserver>()) target.gameObject.AddComponent<StackLaunchObserver>();
        }

        private void Awake()
        {
            player = GetComponent<PlayerActionController>();
            body = GetComponent<Rigidbody2D>();
            capsule = GetComponent<CapsuleCollider2D>();
            ClearObservation();
        }

        private void FixedUpdate()
        {
            var ui = PresentationRuntime.Instance;
            if (!ui || !ui.CanPresent || ui.Scene.player != player || ui.flag_taught_stack_launch ||
                player.IsRespawning || player.IsInConversation || !body.simulated)
            { ClearObservation(); return; }
            if (!controls || controls.gameObject.scene != gameObject.scene)
                foreach (var candidate in FindObjectsByType<BlockManipulation>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (candidate.gameObject.scene == gameObject.scene) { controls = candidate; break; }
            if (!controls) return;

            Collider2D top = SupportingBlock();
            Rigidbody2D lower = top ? HeldLowerBlock(top) : null;
            if (top && lower)
            {
                Vector2 speed = lower.linearVelocity;
                float acceleration = lower == lastLower ? (speed - lowerVelocity).magnitude / Mathf.Max(.001f, Time.fixedDeltaTime) : 0f;
                bool shaken = speed.magnitude >= 2.5f || Mathf.Abs(lower.angularVelocity) >= 60f || acceleration >= 18f;
                lastLower = lower; lowerVelocity = speed;
                if (shaken)
                {
                    armedUntil = Time.time + .8f;
                    groundFeet = capsule.bounds.min.y;
                }
            }
            else if (!lower) lastLower = null;

            if (top)
            {
                airborneCandidate = false;
                return;
            }
            if (!airborneCandidate && Time.time <= armedUntil && body.linearVelocityY >= minimumTakeoffSpeed)
            {
                airborneCandidate = true;
                candidateUntil = Time.time + 1.5f;
            }
            if (!airborneCandidate) return;
            if (Time.time > candidateUntil || body.linearVelocityY <= 0f)
            { airborneCandidate = false; return; }
            if (capsule.bounds.min.y - groundFeet < minimumRise) return;
            ClearObservation();
            ui.ReportStackLaunch();
        }

        private Collider2D SupportingBlock()
        {
            int count = capsule.GetContacts(actorContacts);
            for (int i = 0; i < count; i++)
            {
                var hit = actorContacts[i];
                Collider2D other = Other(hit, body);
                if (!other || other.isTrigger || !other.attachedRigidbody ||
                    !other.attachedRigidbody.GetComponent<ManipulableBlock>()) continue;
                if (hit.point.y > capsule.bounds.min.y + .45f || Mathf.Abs(hit.normal.y) < .35f) continue;
                return other;
            }
            return null;
        }

        private Rigidbody2D HeldLowerBlock(Collider2D top)
        {
            Rigidbody2D topBody = top.attachedRigidbody;
            int count = topBody.GetContacts(stackContacts);
            for (int i = 0; i < count; i++)
            {
                var hit = stackContacts[i];
                Collider2D other = Other(hit, topBody);
                var lower = other ? other.attachedRigidbody : null;
                if (!lower || lower == body || lower == topBody || !lower.GetComponent<ManipulableBlock>() ||
                    !controls.IsHolding(lower) || other.bounds.center.y >= top.bounds.center.y - .03f ||
                    hit.point.y > top.bounds.center.y || Mathf.Abs(hit.normal.y) < .35f) continue;
                return lower;
            }
            return null;
        }

        private static Collider2D Other(ContactPoint2D hit, Rigidbody2D self) =>
            hit.collider && hit.collider.attachedRigidbody != self ? hit.collider : hit.otherCollider;

        private void ClearObservation()
        {
            armedUntil = candidateUntil = float.NegativeInfinity;
            airborneCandidate = false; lastLower = null;
        }
        private void OnDisable() => ClearObservation();
    }
}
