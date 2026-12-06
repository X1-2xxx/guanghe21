using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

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

        private const float BoardSeconds = .58f;
        private const float DismountSeconds = .45f;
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

        internal Campfire Third => thirdFloorCheckpoint;
        internal Rigidbody2D Wheel => rotorBody;
        internal Transform Princess => princess;
        internal Transform Roof => roofDismount;
        internal PlatformEffector2D[] Blades => bladeSurfaces;
        internal bool Finished;
        internal void RestoreAwaitingDialogue() => phase = Phase.AwaitingDialogue;
        internal void ResumeBattle()
        {
            var art = princess.GetComponentInChildren<SpriteRenderer>();
            princess.position += roofDismount.position - new Vector3(art.bounds.center.x, art.bounds.min.y, princess.position.z);
            phase = Phase.OnRoof;
        }
        [System.Serializable] private sealed class RideState
        {
            public int phase;
            public float remainingAngle, boardElapsed, dismountElapsed, entryElapsed, entryStart, entryEnd;
            public Vector3 boardStart, feetToRoot, dismountStart, princessPosition;
        }
        internal string CaptureRideState() => JsonUtility.ToJson(new RideState {
            phase = (int)phase, remainingAngle = remainingAngle, boardElapsed = boardElapsed,
            dismountElapsed = dismountElapsed, entryElapsed = entryElapsed, entryStart = entryStart, entryEnd = entryEnd,
            boardStart = boardStart, feetToRoot = feetToRoot, dismountStart = dismountStart, princessPosition = princess.position
        });
        internal bool RestoreRideState(string json)
        {
            if (string.IsNullOrEmpty(json)) return false;
            var saved = JsonUtility.FromJson<RideState>(json);
            if (saved == null || !System.Enum.IsDefined(typeof(Phase), saved.phase)) return false;
            phase = (Phase)saved.phase; remainingAngle = saved.remainingAngle; boardElapsed = saved.boardElapsed;
            dismountElapsed = saved.dismountElapsed; entryElapsed = saved.entryElapsed;
            entryStart = saved.entryStart; entryEnd = saved.entryEnd;
            boardStart = saved.boardStart; feetToRoot = saved.feetToRoot; dismountStart = saved.dismountStart;
            princess.position = saved.princessPosition;
            AlignSurfaces(0f);
            return true;
        }
        private void Awake() { entryEnd = rotorBody ? rotorBody.rotation : 0f; AlignSurfaces(0f); }

        /// <summary>正式台词到达风车登场节点时，叶片从室外转入阁楼。</summary>
        public void EnterBlade()
        {
            if (!AwaitingDialogue || phase == Phase.BladeEntering || !rotorBody) return;
            entryEnd = rotorBody.rotation;
            entryStart = entryEnd + 18f;
            rotorBody.rotation = entryStart;
            entryElapsed = 0f; phase = Phase.BladeEntering;
            AlignSurfaces(0f);
        }

        private void Update()
        {
            if (GameStateManager.Current != GameState.Playing) return;
            if (phase == Phase.AwaitingArrival && thirdFloorCheckpoint && thirdFloorCheckpoint.IsCurrent)
            {
                phase = Phase.AwaitingDialogue;
                onDialogueRequested?.Invoke();
            }
            // 正式对白暂停世界物理，但叶片登场、载公主离场仍应按演出时钟继续。
            if (DialoguePausesWorld) AdvanceRotor(Time.unscaledDeltaTime, true);

            var keyboard = Keyboard.current;
            if (!GetComponent<MillBattle>() && AwaitingDialogue && keyboard != null &&
                (keyboard.digit0Key.wasPressedThisFrame || keyboard.numpad0Key.wasPressedThisFrame))
                CompleteDialogue();
        }

        private void FixedUpdate()
        {
            if (!DialoguePausesWorld) AdvanceRotor(Time.fixedDeltaTime, false);
        }

        private bool DialoguePausesWorld => GamePresentation.PresentationRuntime.Instance &&
            GamePresentation.PresentationRuntime.Instance.Director != null &&
            GamePresentation.PresentationRuntime.Instance.Director.WorldPaused;

        private void AdvanceRotor(float delta, bool immediate)
        {
            if (!Finished && rotorBody && GameStateManager.Current == GameState.Playing && phase == Phase.BladeEntering)
            {
                entryElapsed += delta;
                float rotation = Mathf.Lerp(entryStart, entryEnd, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(entryElapsed / .9f)));
                AlignSurfaces(Mathf.DeltaAngle(rotorBody.rotation, rotation));
                ApplyRotation(rotation, immediate);
                if (entryElapsed >= .9f) phase = Phase.AwaitingDialogue;
                return;
            }
            if (Finished || !rotorBody || GameStateManager.Current != GameState.Playing ||
                (phase != Phase.Riding && phase != Phase.Dismounting && phase != Phase.OnRoof)) return;

            float step = degreesPerSecond * delta;
            if (phase == Phase.Riding) step = Mathf.Min(remainingAngle, step);
            AlignSurfaces(-step);
            ApplyRotation(rotorBody.rotation - step, immediate);

            if (phase != Phase.Riding) return;
            remainingAngle -= step;
            if (remainingAngle > 0f) return;

            phase = Phase.Dismounting;
            // MoveRotation completes after FixedUpdate. Use the exact crest for takeoff.
            dismountStart = rotor.position + Vector3.up * Vector2.Distance(rotor.position, riderPoint.position)
                + feetToRoot;
        }

        private void ApplyRotation(float angle, bool immediate)
        { if (immediate) rotorBody.rotation = angle; else rotorBody.MoveRotation(angle); }

        private void AlignSurfaces(float turn)
        {
            if (bladeSurfaces == null) return;
            foreach (var surface in bladeSurfaces)
            {
                if (!surface) continue;
                // The upward-facing side changes when a blade rotates past vertical.
                float angle = (surface.transform.eulerAngles.z + turn) * Mathf.Deg2Rad;
                surface.rotationalOffset = Mathf.Cos(angle) < 0f ? 180f : 0f;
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
                princess.position = Vector3.Lerp(boardStart, riderPoint.position + feetToRoot, progress)
                    + Vector3.up * (4f * 1.05f * progress * (1f - progress));
                if (progress >= 1f) phase = Phase.Riding;
            }
            else if (phase == Phase.Riding)
                princess.position = riderPoint.position + feetToRoot;
            else if (phase == Phase.Dismounting)
            {
                dismountElapsed += delta;
                float progress = Mathf.Clamp01(dismountElapsed / DismountSeconds);
                // Carry a little clockwise momentum into the hop, then settle at the checkpoint.
                float arc = 4f * progress * (1f - progress);
                princess.position = Vector3.Lerp(dismountStart, roofDismount.position + feetToRoot, progress * progress)
                    + new Vector3(.35f, .22f, 0f) * arc;
                if (progress < 1f) return;
                phase = Phase.OnRoof;
                onPrincessReachedRoof?.Invoke();
            }
        }

        public void CompleteDialogue()
        {
            if (!AwaitingDialogue || !thirdFloorCheckpoint || !thirdFloorCheckpoint.IsCurrent ||
                GameStateManager.Current != GameState.Playing || !rotorBody || !rotor || !riderPoint ||
                !princess || !roofDismount) return;

            if (phase == Phase.BladeEntering)
            {
                rotorBody.rotation = entryEnd;
                AlignSurfaces(0f);
            }

            var radius = riderPoint.position - rotor.position;
            float startAngle = Mathf.Atan2(radius.y, radius.x) * Mathf.Rad2Deg;
            remainingAngle = Mathf.Repeat(startAngle - 90f, 360f);
            // Both scene markers indicate foot contact, independent of the sprite pivot.
            var art = princess.GetComponentInChildren<SpriteRenderer>(true);
            feetToRoot = Vector3.zero;
            if (art && art.sprite)
            {
                var bounds = art.sprite.bounds;
                var feet = art.transform.TransformPoint(new Vector3(bounds.center.x, bounds.min.y, 0f));
                feetToRoot = princess.position - feet;
            }
            boardStart = princess.position;
            boardElapsed = 0f;
            phase = Phase.Boarding;
            var presentation = GamePresentation.PresentationRuntime.Instance;
            if (!GetComponent<MillBattle>() && presentation && presentation.CanPresent)
                presentation.PlayCamera("mill_princess_ride", BoardSeconds + remainingAngle / degreesPerSecond + DismountSeconds + .35f);
        }
    }
}
