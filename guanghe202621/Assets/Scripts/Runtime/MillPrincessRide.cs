using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace LevelKit
{
    [DisallowMultipleComponent]
    [AddComponentMenu("Level Kit/Mill Princess Ride")]
    public sealed class MillPrincessRide : MonoBehaviour
    {
        [SerializeField] private Campfire thirdFloorCheckpoint;
        [SerializeField] private Transform rotor;
        [SerializeField] private Transform riderPoint;
        [SerializeField] private Transform princess;
        [SerializeField] private Rigidbody2D rotorBody;
        [SerializeField] private PlatformEffector2D[] bladeSurfaces;
        [SerializeField] private Transform roofDismount;
        [SerializeField, Min(1f)] private float degreesPerSecond = 42f;
        [SerializeField] private UnityEvent onDialogueRequested;
        [SerializeField] private UnityEvent onPrincessReachedRoof;

        internal const float BoardSeconds = .58f;
        private const float DismountSeconds = .78f;
        private Vector3 localGrip;
        private Vector3 GripPoint => localGrip == Vector3.zero ? riderPoint.position : rotor.TransformPoint(localGrip);
        internal float RideSecondsLeft => remainingAngle / Mathf.Max(1f, degreesPerSecond);
        private enum Phase { AwaitingArrival, AwaitingDialogue, Boarding, Riding, Dismounting, OnRoof, BladeEntering }
        private Phase phase;
        private float remainingAngle;
        private float boardElapsed;
        private Vector3 boardStart;
        private Vector3 feetToRoot;
        private float dismountElapsed;
        private Vector3 dismountStart;
        private float entryElapsed, entryStart, entryEnd;
        public bool AwaitingDialogue => phase == Phase.AwaitingDialogue || phase == Phase.BladeEntering;
        public bool PrincessReachedRoof => phase == Phase.OnRoof;
        public bool HasDeparted => phase == Phase.Boarding || phase == Phase.Riding || phase == Phase.Dismounting || phase == Phase.OnRoof;

        internal bool Boarding => phase == Phase.Boarding;
        internal bool LeavingBlade => phase == Phase.Dismounting;
        internal float GripWeight => phase switch
        {
            Phase.Boarding => Mathf.SmoothStep(0f, 1f, boardElapsed / BoardSeconds),
            Phase.Riding => 1f,
            Phase.Dismounting => 1f - Mathf.SmoothStep(0f, 1f, dismountElapsed / DismountSeconds),
            _ => 0f
        };

        internal Campfire Third => thirdFloorCheckpoint;
        internal Rigidbody2D Wheel => rotorBody;
        internal Transform Princess => princess;
        internal Transform Roof => roofDismount;
        internal PlatformEffector2D[] Blades => bladeSurfaces;
        internal bool FinaleStarted { get; private set; }
        internal bool FinaleParked => FinaleStarted && parkingElapsed >= parkingDuration;
        private float parkingStart, parkingTurn, parkingElapsed, parkingDuration;

        internal void BeginFinale(Bounds clearView)
        {
            if (FinaleStarted) return;
            FinaleStarted = true;
            parkingStart = rotorBody.rotation;
            parkingTurn = FindParkingTurn(clearView);
            parkingDuration = parkingTurn == 0f ? 0f : Mathf.Clamp(Mathf.Abs(parkingTurn) / 120f, .12f, .45f);
            rotorBody.interpolation = RigidbodyInterpolation2D.None;
            rotorBody.angularVelocity = 0f;
            rotorBody.MoveRotation(parkingStart);
            foreach (var collider in rotorBody.GetComponentsInChildren<Collider2D>(true))
                if (collider.attachedRigidbody == rotorBody) collider.enabled = false;
        }

        private float FindParkingTurn(Bounds clearView)
        {
            var blades = new List<(SpriteRenderer art, Vector2 center, Vector2 width, Vector2 height)>();
            if (bladeSurfaces != null)
            {
                foreach (var surface in bladeSurfaces)
                {
                    if (!surface) continue;
                    foreach (var art in surface.transform.parent.GetComponentsInChildren<SpriteRenderer>())
                    {
                        if (!art.enabled || !art.sprite) continue;
                        var bounds = art.localBounds;
                        blades.Add((art, (Vector2)art.transform.TransformPoint(bounds.center) - rotorBody.position,
                            art.transform.TransformVector(Vector3.right * bounds.extents.x),
                            art.transform.TransformVector(Vector3.up * bounds.extents.y)));
                    }
                }
            }

            // Choose the smallest turn that keeps the whole approach path and both actors visible.
            for (int distance = 0; distance <= 180; distance++)
            {
                if (IsClear(-distance)) return -distance;
                if (distance > 0 && IsClear(distance)) return distance;
            }

            // Altered scene layouts can leave no clear angle. Keep the cast visible in that case.
            foreach (var blade in blades) blade.art.sortingLayerName = "Mechanisms";
            return 0f;

            bool IsClear(float turn)
            {
                var rotation = Quaternion.Euler(0f, 0f, turn);
                foreach (var blade in blades)
                {
                    Vector2 gap = (Vector2)clearView.center - rotorBody.position - (Vector2)(rotation * blade.center);
                    Vector2 width = rotation * blade.width;
                    Vector2 height = rotation * blade.height;
                    if (Mathf.Abs(gap.x) > clearView.extents.x + Mathf.Abs(width.x) + Mathf.Abs(height.x) ||
                        Mathf.Abs(gap.y) > clearView.extents.y + Mathf.Abs(width.y) + Mathf.Abs(height.y)) continue;
                    if (!SeparatedAlong(gap, clearView.extents, width) && !SeparatedAlong(gap, clearView.extents, height))
                        return false;
                }
                return true;
            }
        }

        private static bool SeparatedAlong(Vector2 gap, Vector2 extents, Vector2 bladeHalfAxis)
        {
            Vector2 direction = bladeHalfAxis.normalized;
            float viewExtent = Mathf.Abs(direction.x) * extents.x + Mathf.Abs(direction.y) * extents.y;
            return Mathf.Abs(Vector2.Dot(gap, direction)) > bladeHalfAxis.magnitude + viewExtent;
        }

        private float fixedRotationStep;

        internal Vector2 BladePointVelocity(Vector2 point)
        {
            Vector2 radius = point - rotorBody.position;
            Vector2 nextRadius = Quaternion.Euler(0f, 0f, fixedRotationStep) * radius;
            return (nextRadius - radius) / Time.fixedDeltaTime;
        }
        internal void RestoreAwaitingDialogue() => phase = Phase.AwaitingDialogue;
        internal void ResumeBattle()
        {
            var art = princess.GetComponentInChildren<SpriteRenderer>();
            var bounds = art.sprite.bounds;
            var feet = art.transform.TransformPoint(new Vector3(bounds.center.x, bounds.min.y, 0f));
            princess.position += roofDismount.position - feet;
            phase = Phase.OnRoof;
        }
        [System.Serializable] private sealed class RideState
        {
            public int phase;
            public float remainingAngle, boardElapsed, dismountElapsed, entryElapsed, entryStart, entryEnd;
            public Vector3 boardStart, feetToRoot, dismountStart, princessPosition, localGrip;
        }
        internal string CaptureRideState() => JsonUtility.ToJson(new RideState {
            phase = (int)phase, localGrip = localGrip, remainingAngle = remainingAngle, boardElapsed = boardElapsed,
            dismountElapsed = dismountElapsed, entryElapsed = entryElapsed, entryStart = entryStart, entryEnd = entryEnd,
            boardStart = boardStart, feetToRoot = feetToRoot, dismountStart = dismountStart, princessPosition = princess.position
        });
        internal bool RestoreRideState(string json)
        {
            if (string.IsNullOrEmpty(json)) return false;
            var saved = JsonUtility.FromJson<RideState>(json);
            if (saved == null || !System.Enum.IsDefined(typeof(Phase), saved.phase)) return false;
            localGrip = saved.localGrip;
            phase = (Phase)saved.phase; remainingAngle = saved.remainingAngle; boardElapsed = saved.boardElapsed;
            dismountElapsed = saved.dismountElapsed; entryElapsed = saved.entryElapsed;
            entryStart = saved.entryStart; entryEnd = saved.entryEnd;
            boardStart = saved.boardStart; feetToRoot = saved.feetToRoot; dismountStart = saved.dismountStart;
            princess.position = saved.princessPosition;
            AlignSurfaces(0f);
            return true;
        }
        private void Awake() { entryEnd = rotorBody ? rotorBody.rotation : 0f; AlignSurfaces(0f); }

        private void PlanPickup()
        {
            entryStart = entryEnd = rotorBody.rotation;
            localGrip = Vector3.zero;
            if (!rotor || !riderPoint || !princess) return;
            var performance = princess.GetComponentInChildren<PrincessPerformance>();
            if (!performance || !performance.TryGetReach(out var reach)) return;

            // Choose the next clockwise spoke. The authored marker defines the wooden edge.
            Vector2 spoke = riderPoint.position - rotor.position;
            Vector2 target = reach - rotor.position;
            if (spoke.sqrMagnitude < .001f || target.sqrMagnitude < .001f) return;
            float turn = Vector2.SignedAngle(spoke, target);
            float quarter = Mathf.Ceil(turn / 90f) * 90f;
            entryEnd = entryStart + turn - quarter;
            float radius = Mathf.Min(target.magnitude, spoke.magnitude);
            Vector3 offset = Quaternion.Euler(0, 0, quarter) * (Vector3)(spoke.normalized * radius);
            localGrip = rotor.InverseTransformPoint(rotor.position + offset);
        }

        /// <summary>正式台词到达风车登场节点时，叶片从室外转入阁楼。</summary>
        public void EnterBlade()
        {
            if (!AwaitingDialogue || phase == Phase.BladeEntering || !rotorBody) return;
            PlanPickup();
            entryElapsed = 0f; phase = Phase.BladeEntering;
            AlignSurfaces(0f);
            GameEventCenter.RequestSfx(GameplaySfx.WindmillStart);
        }

        internal bool WaitingForLanding => phase == Phase.AwaitingArrival;
        internal void Arrive()
        {
            if (!WaitingForLanding) return;
            phase = Phase.AwaitingDialogue;
            onDialogueRequested?.Invoke();
        }

        private void Update()
        {
            if (GameStateManager.Current != GameState.Playing) return;
            if (!GetComponent<MillBattle>() && thirdFloorCheckpoint && thirdFloorCheckpoint.IsCurrent) Arrive();
            if (FinaleStarted)
            {
                if (FinaleParked) return;
                parkingElapsed += Time.unscaledDeltaTime;
                float angle = parkingStart + parkingTurn * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(parkingElapsed / parkingDuration));
                // With physics paused, a Rigidbody2D angle alone does not update the rendered transform.
                rotorBody.rotation = angle;
                rotorBody.transform.rotation = Quaternion.Euler(0f, 0f, angle);
                return;
            }
            // 正式对白暂停世界物理，但叶片登场、载公主离场仍应按演出时钟继续。
            if (DialoguePausesWorld) AdvanceRotor(Time.unscaledDeltaTime, true);
        }

        private void FixedUpdate()
        {
            fixedRotationStep = 0f;
            if (!FinaleStarted && !DialoguePausesWorld) AdvanceRotor(Time.fixedDeltaTime, false);
        }

        private bool DialoguePausesWorld => GamePresentation.PresentationRuntime.Instance &&
            GamePresentation.PresentationRuntime.Instance.Director != null &&
            GamePresentation.PresentationRuntime.Instance.Director.WorldPaused;

        private void AdvanceRotor(float delta, bool immediate)
        {
            if (rotorBody && GameStateManager.Current == GameState.Playing && phase == Phase.BladeEntering)
            {
                entryElapsed += delta;
                float rotation = Mathf.Lerp(entryStart, entryEnd, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(entryElapsed / .9f)));
                AlignSurfaces(Mathf.DeltaAngle(rotorBody.rotation, rotation));
                ApplyRotation(rotation, immediate);
                if (entryElapsed >= .9f) phase = Phase.AwaitingDialogue;
                return;
            }
            if (!rotorBody || GameStateManager.Current != GameState.Playing ||
                (phase != Phase.Riding && phase != Phase.Dismounting && phase != Phase.OnRoof)) return;

            float step = degreesPerSecond * delta;
            if (phase == Phase.Riding) step = Mathf.Min(remainingAngle, step);
            AlignSurfaces(-step);
            ApplyRotation(rotorBody.rotation - step, immediate);

            if (phase != Phase.Riding) return;
            remainingAngle -= step;
            if (remainingAngle > 0f) return;

            phase = Phase.Dismounting;
            FindAnyObjectByType<AudioManager>()?.PlayStoryJump();
            // MoveRotation completes after FixedUpdate. Use the exact crest for takeoff.
            dismountStart = rotor.position + Vector3.up * Vector2.Distance(rotor.position, GripPoint)
                + feetToRoot;
        }

        private void ApplyRotation(float angle, bool immediate)
        {
            if (immediate) rotorBody.rotation = angle;
            else
            {
                fixedRotationStep = Mathf.DeltaAngle(rotorBody.rotation, angle);
                rotorBody.MoveRotation(angle);
            }
        }

        private void AlignSurfaces(float turn)
        {
            if (bladeSurfaces == null) return;
            foreach (var surface in bladeSurfaces)
            {
                if (!surface) continue;
                // The upward-facing side changes when a blade rotates past vertical.
                float angle = (surface.transform.eulerAngles.z + turn) * Mathf.Deg2Rad;
                float offset = Mathf.Cos(angle) < 0f ? 180f : 0f;
                // Reassigning the effector clears its contacts, even when the angle is unchanged.
                if (surface.rotationalOffset != offset) surface.rotationalOffset = offset;
            }
        }

        private void LateUpdate()
        {
            if (GameStateManager.Current != GameState.Playing) return;
            float delta = DialoguePausesWorld ? Time.unscaledDeltaTime : Time.deltaTime;
            if (phase == Phase.Boarding)
            {
                boardElapsed += delta;
                float progress = Mathf.Clamp01(boardElapsed / BoardSeconds);
                princess.position = Vector3.Lerp(boardStart, GripPoint + feetToRoot, GripWeight)
                    + Vector3.up * (4f * .28f * progress * (1f - progress));
                if (progress >= 1f) phase = Phase.Riding;
            }
            else if (phase == Phase.Riding)
                princess.position = GripPoint + feetToRoot;
            else if (phase == Phase.Dismounting)
            {
                dismountElapsed += delta;
                float progress = Mathf.Clamp01(dismountElapsed / DismountSeconds);
                // Carry a little clockwise momentum into the hop, then settle at the checkpoint.
                float arc = 4f * progress * (1f - progress);
                princess.position = Vector3.Lerp(dismountStart, roofDismount.position + feetToRoot, 1f - GripWeight)
                    + new Vector3(.25f, 1.12f, 0f) * arc;
                if (progress < 1f) return;
                phase = Phase.OnRoof;
                onPrincessReachedRoof?.Invoke();
            }
        }

        public void CompleteDialogue()
        {
            if (!AwaitingDialogue ||
                GameStateManager.Current != GameState.Playing || !rotorBody || !rotor || !riderPoint ||
                !princess || !roofDismount) return;

            if (localGrip == Vector3.zero) PlanPickup();
            if (phase == Phase.BladeEntering || Mathf.Abs(Mathf.DeltaAngle(rotorBody.rotation, entryEnd)) > .01f)
            {
                rotorBody.rotation = entryEnd;
                rotor.rotation = Quaternion.Euler(0f, 0f, entryEnd);
                AlignSurfaces(0f);
            }

            var radius = GripPoint - rotor.position;
            float startAngle = Mathf.Atan2(radius.y, radius.x) * Mathf.Rad2Deg;
            remainingAngle = Mathf.Repeat(startAngle - 90f, 360f);
            // The root follows the marker. PrincessPerformance offsets only the drawing to pin the hand.
            var art = princess.GetComponentInChildren<SpriteRenderer>(true);
            feetToRoot = Vector3.zero;
            if (art && art.sprite)
            {
                var bounds = art.sprite.bounds;
                var feet = art.transform.TransformPoint(new Vector3(bounds.center.x, bounds.min.y, 0f));
                feetToRoot = princess.position - feet;
            }
            boardStart = princess.position;
            boardElapsed = dismountElapsed = 0f;
            phase = Phase.Boarding;
            FindAnyObjectByType<AudioManager>()?.PlayStoryJump();
            var presentation = GamePresentation.PresentationRuntime.Instance;
            if (!GetComponent<MillBattle>() && presentation && presentation.CanPresent)
                presentation.PlayCamera("mill_princess_ride", BoardSeconds + remainingAngle / degreesPerSecond + DismountSeconds + .35f);
        }
    }
}
