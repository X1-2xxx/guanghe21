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
        private enum Phase { AwaitingArrival, AwaitingDialogue, Boarding, Riding, Dismounting, OnRoof }
        private Phase phase;
        private float remainingAngle;
        private float boardElapsed;
        private Vector3 boardStart;
        private Vector3 feetToRoot;
        private float dismountElapsed;
        private Vector3 dismountStart;
        public bool AwaitingDialogue => phase == Phase.AwaitingDialogue;
        public bool PrincessReachedRoof => phase == Phase.OnRoof;

        internal Campfire Third => thirdFloorCheckpoint;
        internal Rigidbody2D Wheel => rotorBody;
        internal Transform Princess => princess;
        internal Transform Roof => roofDismount;
        internal PlatformEffector2D[] Blades => bladeSurfaces;
        internal bool Finished;
        internal void ResumeBattle()
        {
            var art = princess.GetComponentInChildren<SpriteRenderer>();
            princess.position += roofDismount.position - new Vector3(art.bounds.center.x, art.bounds.min.y, princess.position.z);
            phase = Phase.OnRoof;
        }
        private void Awake() => AlignSurfaces(0f);

        private void Update()
        {
            if (GameStateManager.Current != GameState.Playing) return;
            if (phase == Phase.AwaitingArrival && thirdFloorCheckpoint && thirdFloorCheckpoint.IsCurrent)
            {
                phase = Phase.AwaitingDialogue;
                onDialogueRequested?.Invoke();
            }

            var keyboard = Keyboard.current;
            if (!GetComponent<MillBattle>() && AwaitingDialogue && keyboard != null &&
                (keyboard.digit0Key.wasPressedThisFrame || keyboard.numpad0Key.wasPressedThisFrame))
                CompleteDialogue();
        }

        private void FixedUpdate()
        {
            if (Finished || !rotorBody || GameStateManager.Current != GameState.Playing ||
                (phase != Phase.Riding && phase != Phase.Dismounting && phase != Phase.OnRoof)) return;

            float step = degreesPerSecond * Time.fixedDeltaTime;
            if (phase == Phase.Riding) step = Mathf.Min(remainingAngle, step);
            AlignSurfaces(-step);
            rotorBody.MoveRotation(rotorBody.rotation - step);

            if (phase != Phase.Riding) return;
            remainingAngle -= step;
            if (remainingAngle > 0f) return;

            phase = Phase.Dismounting;
            // MoveRotation completes after FixedUpdate. Use the exact crest for takeoff.
            dismountStart = rotor.position + Vector3.up * Vector2.Distance(rotor.position, riderPoint.position)
                + feetToRoot;
        }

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
            if (phase == Phase.Boarding)
            {
                boardElapsed += Time.deltaTime;
                float progress = Mathf.Clamp01(boardElapsed / BoardSeconds);
                princess.position = Vector3.Lerp(boardStart, riderPoint.position + feetToRoot, progress)
                    + Vector3.up * (4f * 1.05f * progress * (1f - progress));
                if (progress >= 1f) phase = Phase.Riding;
            }
            else if (phase == Phase.Riding)
                princess.position = riderPoint.position + feetToRoot;
            else if (phase == Phase.Dismounting)
            {
                dismountElapsed += Time.deltaTime;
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
