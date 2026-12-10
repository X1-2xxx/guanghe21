using System.Collections.Generic;
using UnityEngine;

namespace LevelKit
{
    internal sealed class PlayerTraversal
    {
        private const float Skin = 0.015f;
        private const float GroundProbe = 0.075f;
        private const float RunupDropProbe = 0.20f;
        private const float MaxRunupSlopeAngle = 15f;
        private static readonly float RunupMinNormalY = Mathf.Cos(MaxRunupSlopeAngle * Mathf.Deg2Rad);
        private const float FlatNormalTolerance = 0.02f;
        private const float JumpWindup = 0.14f;
        private const float ImpactPause = 0.15f;
        private const float HeightTolerance = 0.001f;
        private const float SurfaceNormalTolerance = 0.00005f;
        internal bool CanRideBlade => plan == null && !risingFromLaunch;
        private readonly PlayerActionController player;
        private readonly Rigidbody2D body;
        private readonly CapsuleCollider2D capsule;
        private readonly List<RaycastHit2D> hits = new List<RaycastHit2D>();
        private readonly List<ContactPoint2D> contacts = new List<ContactPoint2D>();
        private readonly ContactFilter2D solids;
        private readonly float walkableNormal;

        private MotionPlan plan;
        private IBreakable lastTarget;
        private bool hitAccepted;
        private float impactRemaining;
        private bool risingFromLaunch;
        private bool bedBounceInProgress;
        private bool launchedJumpInProgress;
        private Rigidbody2D rotatingSupport, previousRotatingSupport;
        private Vector2 rotatingSupportVelocity, velocityBeforeMovement;
        private bool slidingOffBlade;
        public int ConsecutiveBedBounces { get; private set; }
        public void ResetBedBounceChain() => ConsecutiveBedBounces = 0;

        // Only actual foot support counts. The wider walking probe can see a floor
        // before landing, and a cast starting inside a side wall can report an upward normal.
        internal bool StandingOn(Collider2D surface = null)
        {
            float feet = capsule.bounds.min.y;
            capsule.GetContacts(solids, contacts);
            foreach (var contact in contacts)
                if (contact.enabled && contact.point.y < capsule.bounds.center.y &&
                    contact.normal.y > .35f && (!surface || contact.collider == surface || contact.otherCollider == surface))
                    return true;
            if (body.linearVelocityY > .05f || body.linearVelocityY < -.5f) return false;
            CastSolid(body.position, body.rotation, Vector2.down, Skin + .01f);
            foreach (var hit in hits)
                if ((!surface || hit.collider == surface) && hit.normal.y > .5f &&
                    Mathf.Abs(hit.point.y - feet) < .04f) return true;
            return false;
        }

        internal bool AudioGrounded => plan != null ? !plan.IsJump : !risingFromLaunch && FindSupport(body.position, GroundProbe, out _);

        internal bool HasFlatRunupSupport(int direction, float stride)
        {
            if (plan != null || risingFromLaunch || launchedJumpInProgress)
                return false;

            // Keep the runup over small drops and shallow downhill seams with ground just below.
            float probe = body.linearVelocityY <= 0f ? RunupDropProbe : GroundProbe;
            if (!FindSupport(body.position, probe, out var support) || support.normal.y < RunupMinNormalY)
                return false;

            // The next step can already be on a slope while the capsule still rests on level ground.
            return !FindBlockingHit(body.position, new Vector2(direction, 0f), stride + Skin, out var ahead) ||
                   !IsWalkable(ahead.normal) || ahead.normal.y >= RunupMinNormalY;
        }

        internal bool IsSlidingDownSteepSlope(int direction)
        {
            if (plan != null || risingFromLaunch || body.linearVelocityY > 0f) return false;

            float footTop = capsule.bounds.center.y;
            capsule.GetContacts(solids, contacts);
            foreach (var contact in contacts)
                if (contact.point.y <= footTop && IsSteepDownhill(contact.normal, direction))
                    return true;

            // Catch a descent before a thin or rotating slope briefly loses contact.
            CastSolid(body.position, body.rotation, Vector2.down, GroundProbe);
            foreach (var hit in hits)
            {
                if (hit.point.y > footTop || hit.normal.y <= .15f) continue;
                return IsSteepDownhill(hit.normal, direction);
            }
            return false;
        }

        private bool IsSteepDownhill(Vector2 normal, int direction) =>
            normal.y > .15f && !IsWalkable(normal) && normal.x * direction > FlatNormalTolerance;

        // A real, walkable support with settled relative velocity; a scripted movement plan is not a landing.
        internal bool HasSettledSupport
        {
            get
            {
                if (plan != null || !FindSupport(body.position, Skin, out var support)) return false;
                Vector2 surfaceVelocity = support.rigidbody ? support.rigidbody.GetPointVelocity(support.point) : Vector2.zero;
                return Mathf.Abs(Vector2.Dot(body.linearVelocity - surfaceVelocity, support.normal)) <= .1f;
            }
        }

        public bool IsJumping => (plan != null && plan.IsJump) || launchedJumpInProgress;

        private sealed class MotionPlan
        {
            public Vector2 Start, Landing;
            public float ClearY, RiseTime, CrossTime, SettleTime, Windup, Arc;
            public float Elapsed;
            public bool IsJump, TakeoffPlayed;
            public float Duration => Windup + RiseTime + CrossTime + SettleTime;

            public Vector2 PositionAt(float time)
            {
                float elapsed = time - Windup;
                if (elapsed <= 0f) return Start;
                if (elapsed < RiseTime)
                    return new Vector2(Start.x, Mathf.SmoothStep(Start.y, ClearY, elapsed / RiseTime));
                elapsed -= RiseTime;
                if (elapsed < CrossTime)
                {
                    float progress = elapsed / CrossTime;
                    return new Vector2(Mathf.SmoothStep(Start.x, Landing.x, progress),
                        ClearY + Mathf.Sin(progress * Mathf.PI) * Arc);
                }
                return new Vector2(Landing.x, Mathf.SmoothStep(ClearY, Landing.y, (elapsed - CrossTime) / SettleTime));
            }
        }

        public PlayerTraversal(PlayerActionController player, Rigidbody2D body, CapsuleCollider2D capsule, float maxSlopeAngle)
        {
            this.player = player;
            this.body = body;
            this.capsule = capsule;
            var filter = new ContactFilter2D { useTriggers = false };
            filter.SetLayerMask(Physics2D.GetLayerCollisionMask(body.gameObject.layer));
            solids = filter;
            walkableNormal = Mathf.Cos(maxSlopeAngle * Mathf.Deg2Rad);
        }

        // Read-only prediction on a separate planner instance. Uses the same capsule casts, slope limits and step planning as walking.
        internal bool CanTraverseSpan(Rect span, float surfaceY, float stepHeight)
        {
            if (!capsule || !capsule.enabled || !body || !body.simulated) return false;
            var bounds = capsule.bounds;
            float radius = bounds.extents.x;
            float centerOffsetX = bounds.center.x - body.position.x;
            float footOffsetY = bounds.min.y - body.position.y;
            Vector2 probe = new Vector2(span.xMin - radius - .12f - centerOffsetX, surfaceY - footOffsetY + Skin);
            float destinationX = span.xMax + radius + .12f - centerOffsetX;
            if (!FindSupport(probe, stepHeight + GroundProbe, out var initial)) return false;
            probe.y += Skin - initial.distance;
            for (int guard = 0; guard < 256 && probe.x < destinationX - .001f; guard++)
            {
                if (!FindSupport(probe, GroundProbe, out var support)) return false;
                float groundY = probe.y - support.distance;
                float stride = Mathf.Min(.08f, destinationX - probe.x);
                bool blocked = FindBlockingHit(probe, Vector2.right, stride + Skin, out var obstacle);
                if (blocked && !IsWalkable(obstacle.normal))
                {
                    float advance = obstacle.distance + radius + .12f;
                    if (!TryPlan(probe, groundY, Vector2.right, advance, stepHeight, false, 2.5f, out _)) return false;
                    probe = plan.Landing; plan = null;
                    continue;
                }
                Vector2 normal = blocked ? obstacle.normal : support.normal;
                Vector2 next = probe + Vector2.right * stride;
                if (IsWalkable(normal) && Mathf.Abs(normal.x) > FlatNormalTolerance) next.y -= stride * normal.x / normal.y;
                if (!FindSupport(next, stepHeight + GroundProbe, out var landing)) return false;
                float nextY = next.y - landing.distance + Skin;
                if (nextY - probe.y > stepHeight + HeightTolerance + Skin) return false;
                next.y = nextY; probe = next;
            }
            return probe.x >= destinationX - .001f;
        }

        public void Tick(int direction, float speed, float stepHeight, float jumpHeight, float deltaTime)
        {
            if (AdvancePlan(deltaTime)) return;
            if (impactRemaining > 0f)
            {
                impactRemaining -= deltaTime;
                body.linearVelocityX = 0f;
                return;
            }

            var forward = new Vector2(direction, 0f);
            var origin = body.position;
            float stride = speed * deltaTime;
            RaycastHit2D support = default;
            bool grounded = !risingFromLaunch && FindSupport(origin, GroundProbe, out support);
            bool facingObstacle = FindBlockingHit(origin, forward, stride + Skin, out var obstacle);
            if (grounded && FindBlockingHit(origin, forward, stride + .12f, out var bridgeEdge) &&
                TryHopOntoBridgeLog(bridgeEdge, support.rigidbody, stepHeight)) return;

            if (facingObstacle && TryImpact(obstacle, forward))
            {
                body.linearVelocityX = 0f;
                return;
            }

            if (!facingObstacle || (grounded && IsWalkable(obstacle.normal)))
            {
                ClearImpact();
                DriveOnSurface(direction * speed, grounded, facingObstacle ? obstacle.normal : support.normal);
                return;
            }

            PlayerActionController.WallStopReason? jumpFailure = null;
            if (grounded)
            {
                float groundY = origin.y - support.distance;
                float advance = obstacle.distance + capsule.bounds.extents.x + 0.12f;
                if (TryPlan(origin, groundY, forward, advance, stepHeight, false, speed, out _) ||
                    TryPlan(origin, groundY, forward, advance, jumpHeight, true, speed, out var normalFailure) ||
                    TryAssistedJump(origin, groundY, forward, advance, jumpHeight, speed, support.rigidbody,
                        obstacle.rigidbody, out var assistedFailure))
                {
                    body.linearVelocityX = 0f;
                    AdvancePlan(deltaTime);
                    return;
                }
                jumpFailure = normalFailure == PlayerActionController.WallStopReason.JumpBlockedOverhead
                    ? normalFailure : assistedFailure ?? normalFailure;
            }

            if (grounded || (!risingFromLaunch && FindFootContact(origin)))
            {
                player.HitWall(direction, jumpFailure ?? ObstacleReason(obstacle), obstacle.collider);
                return;
            }

            body.linearVelocityX = direction * Mathf.Min(speed, Mathf.Max(0f, obstacle.distance - Skin) / deltaTime);
        }

        // Only retry a missed jump at an opted-in block. Keep normal arcs, headroom
        // checks, and the locked jump ability unchanged.
        private bool TryAssistedJump(Vector2 origin, float groundY, Vector2 forward, float advance,
            float jumpHeight, float speed, Rigidbody2D support, Rigidbody2D obstacle,
            out PlayerActionController.WallStopReason? failure)
        {
            failure = null;
            if (jumpHeight <= 0f) return false;
            float extra = Mathf.Max(Allowance(support), Allowance(obstacle));
            return extra > 0f && TryPlan(origin, groundY, forward, advance, jumpHeight + extra, true, speed, out failure);
        }

        private static float Allowance(Rigidbody2D surface) =>
            surface && surface.TryGetComponent<ManipulableBlock>(out var block) ? block.JumpAllowance : 0f;

        private bool TryHopOntoBridgeLog(RaycastHit2D obstacle, Rigidbody2D support, float stepHeight)
        {
            if (!obstacle.rigidbody || obstacle.rigidbody == support || !obstacle.rigidbody.TryGetComponent<DominoTree>(out var log) || !log.IsHorizontalBridgeLog)
                return false;

            float rise = obstacle.collider.bounds.max.y - capsule.bounds.min.y;
            if (rise < -.03f || rise > stepHeight + .2f) return false;
            if (rise <= GroundProbe && support && support.TryGetComponent<DominoTree>(out var currentLog) &&
                currentLog.IsHorizontalBridgeLog) return false;

            // Clear the short edge while letting normal physics carry the character onto the log.
            float gravity = -Physics2D.gravity.y * body.gravityScale;
            if (gravity <= 0f) return false;
            body.linearVelocityX = 0f;
            LaunchUpwards(Mathf.Sqrt(2f * gravity * Mathf.Max(.28f, rise + .2f)));
            return true;
        }

        public void Cancel(bool preserveVerticalVelocity = false)
        {
            if (plan != null && !preserveVerticalVelocity) body.linearVelocityY = 0f;
            plan = null;
            risingFromLaunch = false;
            bedBounceInProgress = false;
            launchedJumpInProgress = false;
            slidingOffBlade = false;
            ClearImpact();
        }

        public void BounceFromBed(Vector2 velocity)
        {
            Cancel();
            if (ConsecutiveBedBounces < int.MaxValue) ConsecutiveBedBounces++;
            bedBounceInProgress = true;
            risingFromLaunch = velocity.y > 0f;
            launchedJumpInProgress = velocity.y > 0f;
            body.linearVelocity = velocity;
        }

        public bool UpdateBedBounce()
        {
            if (!bedBounceInProgress) return false;
            if (risingFromLaunch && body.linearVelocityY <= 0f) risingFromLaunch = false;
            if (risingFromLaunch || !FindSupport(body.position, GroundProbe, out var support)) return true;
            var supportVelocity = support.rigidbody ? support.rigidbody.GetPointVelocity(support.point) : Vector2.zero;
            if (Mathf.Abs(Vector2.Dot(body.linearVelocity - supportVelocity, support.normal)) > 0.1f) return true;
            bedBounceInProgress = false;
            return false;
        }

        public void UpdateAirborneState()
        {
            if (risingFromLaunch && body.linearVelocityY <= 0f) risingFromLaunch = false;
            if (ConsecutiveBedBounces > 0 && !risingFromLaunch && FindSupport(body.position, GroundProbe, out var ground))
            {
                var bounce = ground.collider.GetComponentInParent<HotelBounceBlock>();
                Vector2 supportVelocity = ground.rigidbody ? ground.rigidbody.GetPointVelocity(ground.point) : Vector2.zero;
                if ((!bounce || bounce.Kind != HotelBounceBlock.BlockKind.Bed) &&
                    Mathf.Abs(Vector2.Dot(body.linearVelocity - supportVelocity, ground.normal)) <= .3f)
                    ResetBedBounceChain();
            }
            if (launchedJumpInProgress && !risingFromLaunch && FindSupport(body.position, GroundProbe, out _))
                launchedJumpInProgress = false;
        }

        public float LimitRetreat(int direction, float distance)
        {
            if (distance <= 0f) return 0f;
            if (FindBlockingHit(body.position, new Vector2(direction, 0f), distance + Skin, out var hit))
                return Mathf.Min(distance, Mathf.Max(0f, hit.distance - Skin));
            return distance;
        }

        public void LaunchUpwards(float speed)
        {
            Cancel();
            risingFromLaunch = true;
            launchedJumpInProgress = true;
            float gain = Mathf.Max(0f, speed - body.linearVelocityY);
            body.AddForce(Vector2.up * (body.mass * gain), ForceMode2D.Impulse);
        }

        private void DriveOnSurface(float horizontal, bool grounded, Vector2 normal)
        {
            if (grounded && Mathf.Abs(normal.x) > FlatNormalTolerance && IsWalkable(normal))
            {
                body.linearVelocity = new Vector2(horizontal, -horizontal * normal.x / normal.y);
                return;
            }
            body.linearVelocityX = horizontal;
        }

        internal void BeginPhysicsStep()
        {
            velocityBeforeMovement = body.linearVelocity;
            previousRotatingSupport = rotatingSupport;
            rotatingSupport = null;
        }

        internal bool KeepBladeMomentumInAir()
        {
            if (!slidingOffBlade) return false;
            if (StandingOn()) slidingOffBlade = false;
            return slidingOffBlade;
        }

        internal void LeaveBlade(Vector2 velocity)
        {
            body.linearVelocity = velocity;
            slidingOffBlade = true;
        }

        internal void FollowRotatingSupport(Rigidbody2D support, Vector2 velocity, Vector2 normal)
        {
            if (!CanRideBlade || body.linearVelocityY > Mathf.Max(0f, velocity.y) + 1f) return;
            slidingOffBlade = false;
            if (player.IsActing)
            {
                float horizontal = body.linearVelocityX;
                float vertical = IsWalkable(normal) ? -horizontal * normal.x / normal.y : 0f;
                body.linearVelocity = velocity + new Vector2(horizontal, vertical);
            }
            else
            {
                // Keep downhill motion from the last physics step in the platform's frame.
                Vector2 tangent = new Vector2(normal.y, -normal.x);
                bool sameSupport = previousRotatingSupport == support;
                Vector2 previousPlatformVelocity = sameSupport ? rotatingSupportVelocity : velocity;
                float slideSpeed = Vector2.Dot(velocityBeforeMovement - previousPlatformVelocity, tangent);
                body.linearVelocity = velocity + tangent * slideSpeed;
            }
            rotatingSupport = support;
            rotatingSupportVelocity = velocity;
        }

        private bool TryPlan(Vector2 start, float groundY, Vector2 forward, float advance,
            float riseLimit, bool jump, float speed, out PlayerActionController.WallStopReason? failure)
        {
            failure = null;
            if (riseLimit <= 0f) return false;

            float lift = riseLimit + (jump ? 0.15f : 0.06f);
            if (FindBlockingHit(start, Vector2.up, lift + Skin, out var ceiling))
            {
                float availableLift = ceiling.distance - Skin;
                if (jump && availableLift < lift) failure = PlayerActionController.WallStopReason.JumpBlockedOverhead;
                lift = Mathf.Min(lift, availableLift);
            }
            if (lift <= Skin) return false;

            Vector2 raised = start + Vector2.up * lift;
            Vector2 across = raised + forward * advance;
            if (FindBlockingHit(raised, forward, advance + Skin, out var crossingObstacle))
            {
                if (jump && crossingObstacle.normal.y < -0.05f)
                    failure = PlayerActionController.WallStopReason.JumpBlockedOverhead;
                else if (jump && failure == null && crossingObstacle.distance >= advance - capsule.bounds.extents.x &&
                    HasReachableLedge(across, forward, lift, groundY, riseLimit))
                    failure = PlayerActionController.WallStopReason.JumpLandingTooSmall;
                return false;
            }
            if (!FindSupport(across, lift + GroundProbe, out var top) || across.y - top.distance - groundY <= 0.025f)
            {
                if (jump && failure == null && HasReachableLedge(across, forward, lift, groundY, riseLimit))
                    failure = PlayerActionController.WallStopReason.JumpLandingTooSmall;
                return false;
            }

            float landingGroundY = across.y - top.distance;
            float rise = landingGroundY - groundY;
            if (jump ? rise >= riseLimit - HeightTolerance : rise > riseLimit + HeightTolerance)
                return false;

            Vector2 landing = new Vector2(across.x, landingGroundY + Skin);
            float clearY = Mathf.Min(raised.y, landing.y + (jump ? 0.08f : 0.028f));
            if (clearY < landing.y) return false;
            if (FindBlockingHit(new Vector2(start.x, clearY), forward, advance, out var landingObstacle))
            {
                if (jump && landingObstacle.normal.y < -0.05f)
                    failure = PlayerActionController.WallStopReason.JumpBlockedOverhead;
                else if (jump && failure == null && landingObstacle.distance >= advance - capsule.bounds.extents.x)
                    failure = PlayerActionController.WallStopReason.JumpLandingTooSmall;
                return false;
            }

            plan = new MotionPlan
            {
                Start = start,
                IsJump = jump,
                Landing = landing,
                ClearY = clearY,
                Windup = jump ? JumpWindup : 0f,
                RiseTime = jump ? 0.14f : 0.10f + rise * 0.10f,
                CrossTime = Mathf.Max(jump ? 0.16f : 0.09f, advance / speed),
                SettleTime = jump ? 0.12f : 0.055f,
                Arc = jump ? Mathf.Min(0.05f, Mathf.Max(0f, raised.y - clearY)) : 0f
            };
            if (jump) GamePresentation.PresentationEvents.Report(GamePresentation.PlayEvent.Jumped, player);
            return true;
        }

        // A nearer surface within jumping height distinguishes a cramped ledge from a tall wall or an empty gap.
        private bool HasReachableLedge(Vector2 across, Vector2 forward, float lift, float groundY, float riseLimit)
        {
            Vector2 nearEdge = across - forward * capsule.bounds.extents.x;
            if (!FindSupport(nearEdge, lift + GroundProbe, out var ledge)) return false;
            float rise = nearEdge.y - ledge.distance - groundY;
            return rise > 0.025f && rise < riseLimit - HeightTolerance;
        }

        private bool AdvancePlan(float deltaTime)
        {
            if (plan == null) return false;
            if (plan.Elapsed >= plan.Duration)
            {
                Cancel();
                return false;
            }

            plan.Elapsed = Mathf.Min(plan.Duration, plan.Elapsed + deltaTime);
            if (plan.Elapsed <= plan.Windup)
            {
                body.linearVelocityX = 0f;
                return true;
            }

            if (plan.IsJump && !plan.TakeoffPlayed)
            {
                plan.TakeoffPlayed = true;
                GameEventCenter.RequestSfx(GameplaySfx.JumpTakeoff);
            }
            Vector2 destination = plan.PositionAt(plan.Elapsed);
            Vector2 delta = destination - body.position;
            float distance = delta.magnitude;
            if (distance > HeightTolerance &&
                FindBlockingHit(body.position, delta / distance, distance, out var blocker) &&
                blocker.distance < distance - HeightTolerance)
            {
                bool wall = !IsWalkable(blocker.normal);
                Cancel();
                body.linearVelocityX = 0f;
                if (!wall) return true;

                float direction = Mathf.Sign(delta.x);
                if (Mathf.Abs(delta.x) > HeightTolerance &&
                    blocker.normal.x * direction < -Mathf.Abs(blocker.normal.y) &&
                    TryImpact(blocker, Vector2.right * direction)) return true;

                player.HitWall(player.WalkDirection, ObstacleReason(blocker), blocker.collider);
                return true;
            }

            body.MovePosition(destination);
            return true;
        }

        internal void TryBedBounceImpact(float deltaTime)
        {
            if (impactRemaining > 0f)
            {
                impactRemaining -= deltaTime;
                return;
            }
            if (!player.CanUseRunImpact) return;

            Vector2 motion = body.linearVelocity * deltaTime;
            float direction = player.WalkDirection;
            if (motion.x * direction <= HeightTolerance) return;

            Vector2 forward = new Vector2(direction, 0f);
            float distance = motion.magnitude;
            if (FindBlockingHit(body.position, motion / distance, distance + Skin, out var obstacle) &&
                obstacle.normal.x * direction < -Mathf.Abs(obstacle.normal.y) && TryImpact(obstacle, forward))
                body.linearVelocityX = 0f;
        }

        private bool TryImpact(RaycastHit2D obstacle, Vector2 direction)
        {
            var target = player.CanUseRunImpact ? obstacle.collider.GetComponentInParent<IBreakable>() : null;
            if (target == null)
            {
                ClearImpact();
                return false;
            }
            if (ReferenceEquals(target, lastTarget)) return hitAccepted;

            lastTarget = target;
            hitAccepted = target.TryBreak(player, obstacle.point, direction);
            if (hitAccepted)
            {
                impactRemaining = ImpactPause;
                player.PlayLanceThrust();
            }
            return hitAccepted;
        }

        private void ClearImpact()
        {
            lastTarget = null;
            hitAccepted = false;
            impactRemaining = 0f;
        }

        private void CastSolid(Vector2 position, float angle, Vector2 direction, float distance)
        {
            capsule.Cast(position, angle, direction, solids, hits, distance);
            for (int i = hits.Count - 1; i >= 0; i--)
                if (hits[i].collider && Physics2D.GetIgnoreCollision(capsule, hits[i].collider)) hits.RemoveAt(i);
        }

        private bool FindSupport(Vector2 position, float distance, out RaycastHit2D support)
        {
            CastSolid(position, body.rotation, Vector2.down, distance);
            foreach (var hit in hits)
            {
                if (!IsWalkable(hit.normal)) continue;
                support = hit;
                return true;
            }
            support = default;
            return false;
        }

        private bool FindBlockingHit(Vector2 position, Vector2 direction, float distance, out RaycastHit2D blocking)
        {
            CastSolid(position, body.rotation, direction, distance);
            foreach (var hit in hits)
            {
                if (Vector2.Dot(hit.normal, direction) >= -0.08f) continue;
                blocking = hit;
                return true;
            }
            blocking = default;
            return false;
        }

        private bool FindFootContact(Vector2 position)
        {
            CastSolid(position, body.rotation, Vector2.down, GroundProbe);
            foreach (var hit in hits)
                if (hit.normal.y > 0.05f) return true;
            return false;
        }

        private PlayerActionController.WallStopReason ObstacleReason(RaycastHit2D hit)
        {
            if (hit.normal.y < -0.05f) return PlayerActionController.WallStopReason.ClearanceBlocked;
            // A capsule grazing a hay corner can report a diagonal contact normal
            // even when the box has a walkable top. Do not call that a steep slope.
            if (hit.collider is BoxCollider2D box && Allowance(hit.rigidbody) > 0f &&
                Mathf.Max(Mathf.Abs(box.transform.up.y), Mathf.Abs(box.transform.right.y)) > walkableNormal + SurfaceNormalTolerance)
                return PlayerActionController.WallStopReason.ObstacleTooHigh;
            if (hit.normal.y > 0.05f && !IsWalkable(hit.normal))
                return PlayerActionController.WallStopReason.SlopeTooSteep;
            return PlayerActionController.WallStopReason.ObstacleTooHigh;
        }

        private bool IsWalkable(Vector2 normal) => normal.y > walkableNormal + SurfaceNormalTolerance;
    }
}
