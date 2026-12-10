using System;
using System.Collections.Generic;
using GameSaving;
using UnityEngine;
using UnityEngine.Serialization;

namespace LevelKit
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider2D), typeof(ManipulableBlock), typeof(HingedBlock))]
    public sealed class DominoTree : MonoBehaviour, IBreakable, ISaveGameParticipant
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

        [Header("树干与树桩（仅显示）")]
        [SerializeField] private SpriteRenderer artwork;
        [SerializeField] private Sprite standingArt, fallenArt;
        [SerializeField] private SpriteRenderer stump;
        [SerializeField] private Vector3 standingLocal, cutLocal, bridgeLocal;

        private enum Phase { Standing, Falling, Loose }

        [Serializable]
        private sealed class TreeSaveState
        {
            public Phase phase;
            public Vector2 fallOrigin;
            public bool reachedHorizontal, settlingAfterFall;
        }

        internal const string SaveStateKey = "level.domino-tree";
        string ISaveGameParticipant.SaveKey => SaveStateKey;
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
        private bool settlingAfterFall;
        internal bool SuppressImpactSound => phase == Phase.Falling || settlingAfterFall;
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

        private void ShowTree(bool cut)
        {
            if (!artwork || !stump) return;
            artwork.sprite = cut ? fallenArt : standingArt;
            artwork.transform.localPosition = cut ? cutLocal : standingLocal;
            stump.enabled = cut;
        }

        private void LateUpdate()
        {
            if (!artwork || phase != Phase.Falling) return;
            // Keep the crown aligned at the cut, then settle the log over the original bridge box.
            float t = Mathf.Abs(Mathf.DeltaAngle(upright, transform.eulerAngles.z)) / 90f;
            artwork.transform.localPosition = Vector3.Lerp(cutLocal, bridgeLocal, Mathf.SmoothStep(0f, 1f, t));
        }

        private void OnEnable()
        {
            if (player) player.RespawnedAtCheckpoint += ResetOnReturn;
        }

        private void OnDisable()
        {
            if (player) player.RespawnedAtCheckpoint -= ResetOnReturn;
        }

        public bool TryBreak(PlayerActionController attacker, Vector2 hitPoint, Vector2 direction)
        {
            if (!CanTopple || !attacker || !attacker.BreakEnabled || Mathf.Abs(direction.x) < .5f ||
                hitPoint.y < groundY - .2f || hitPoint.y > groundY + pushHeight) return false;

            BeginFall();
            GameEventCenter.RequestSfx(GameplaySfx.TreeLanding);
            attacker.StopForPresentation();
            return true;
        }

        private void BeginFall()
        {
            phase = Phase.Falling;
            ShowTree(true);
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
            if (GameStateManager.Current != GameState.Playing) return;
            if (settlingAfterFall && (body.IsSleeping() || (manipulation && manipulation.IsHolding(body))))
                settlingAfterFall = false;
            if (phase != Phase.Falling) return;
            if (reachedHorizontal)
            {
                phase = Phase.Loose;
                settlingAfterFall = true;
                LandLoose();
                // Play on landing only during the fall, since repositioning also calls LandLoose.
                GameEventCenter.RequestSfx(GameplaySfx.TreeLanding);
                var grove = transform.parent.GetComponentsInChildren<DominoTree>();
                if (grove.Length == 3 && System.Array.TrueForAll(grove, tree => tree.IsLoose))
                    GamePresentation.PresentationEvents.Report(GamePresentation.PlayEvent.DominoToppled, player, this);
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
            foreach (var hit in hits)
            {
                var otherBody = hit.attachedRigidbody;
                if (!otherBody || otherBody == body || !otherBody.TryGetComponent<DominoTree>(out var other) ||
                    !other.CanTopple || other.transform.parent != transform.parent) continue;
                other.BeginFall();
            }
            body.MovePosition(nextPosition);
            body.MoveRotation(angle);
            reachedHorizontal = Mathf.Abs(Mathf.DeltaAngle(angle, Horizontal)) < .01f;
        }

        private Vector2 PositionAtAngle(float angle)
        {
            float tip = Mathf.Abs(Mathf.DeltaAngle(upright, angle)) / 90f;
            float rise = Mathf.Sin(tip * Mathf.PI * .5f) * trunk.size.x * .5f;
            // Ease out the small root offset caused by the initial tilt so adjacent logs
            // meet at the same place whichever way the player turned them.
            float travel = standingPosition.x - fallOrigin.x + forwardTravel;
            float slide = Mathf.SmoothStep(0f, travel, Mathf.InverseLerp(.15f, .82f, tip));
            return fallOrigin + new Vector2(slide, rise) - Rotate(groundOffset, angle);
        }

        private static Vector2 Rotate(Vector2 offset, float angle) =>
            Quaternion.Euler(0f, 0f, angle) * offset;

        internal float ClampGrabAngle(float target, bool rooted)
        {
            float center = rooted ? upright : Horizontal;
            float range = rooted ? rootedTurn : looseTurn;
            float delta = Mathf.DeltaAngle(center, target);
            return center + Mathf.Clamp(delta, -range, range);
        }

        internal void LandLoose()
        {
            if (artwork) artwork.transform.localPosition = bridgeLocal;
            body.position = PositionAtAngle(Horizontal);
            body.rotation = Horizontal;
            body.bodyType = RigidbodyType2D.Dynamic;
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
            body.WakeUp();
        }

        string ISaveGameParticipant.CaptureSaveState() => JsonUtility.ToJson(new TreeSaveState
        {
            phase = phase,
            fallOrigin = fallOrigin,
            reachedHorizontal = reachedHorizontal,
            settlingAfterFall = settlingAfterFall
        });

        void ISaveGameParticipant.RestoreSaveState(string json)
        {
            var state = string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<TreeSaveState>(json);
            if (state == null)
            {
                RestoreFromSavedPose();
                return;
            }
            phase = state.phase;
            fallOrigin = state.fallOrigin;
            reachedHorizontal = state.reachedHorizontal;
            settlingAfterFall = state.settlingAfterFall;
            ApplySavedPhase();
        }

        internal void RestoreFromSavedPose()
        {
            float angle = Mathf.Abs(Mathf.DeltaAngle(upright, body.rotation));
            if (body.bodyType == RigidbodyType2D.Kinematic) phase = Phase.Falling;
            else if (angle > rootedTurn + 1f || (body.position - standingPosition).sqrMagnitude > .25f)
                phase = Phase.Loose;
            else phase = Phase.Standing;

            fallOrigin = new Vector2(standingPosition.x, groundY);
            reachedHorizontal = phase == Phase.Falling && Mathf.Abs(Mathf.DeltaAngle(body.rotation, Horizontal)) < .01f;
            settlingAfterFall = false;
            ApplySavedPhase();
        }

        private void ApplySavedPhase()
        {
            bool standing = phase == Phase.Standing;
            hinge.enabled = standing;
            pivot.enabled = standing;
            if (standing) pivot.HoldCurrentAngle();
            ShowTree(!standing);
            if (phase == Phase.Loose && artwork) artwork.transform.localPosition = bridgeLocal;
            else if (phase == Phase.Falling) LateUpdate();
        }

        private void ResetOnReturn(Vector2 destination)
        {
            if (destination.x <= resetBeforeX) RestoreStanding();
        }

        internal void RestoreStanding()
        {
            if (manipulation) manipulation.RemoveBlockConnections(body);
            settlingAfterFall = false;
            phase = Phase.Standing;
            ShowTree(false);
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
