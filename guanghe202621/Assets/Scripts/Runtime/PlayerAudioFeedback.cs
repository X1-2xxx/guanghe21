using UnityEngine;

namespace LevelKit
{
    /// <summary>Uses travelled distance for footsteps and airborne-to-ground transitions for landings.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(PlayerActionController))]
    public sealed class PlayerAudioFeedback : MonoBehaviour
    {
        // Two steps per cycle at the default Walk and Run speeds.
        internal const float DefaultWalkStepDistance = 1.33f;
        [SerializeField, Min(.1f)] private float walkStepDistance = DefaultWalkStepDistance;
        [SerializeField, Min(.1f)] private float runStepDistance = .93f;
        [SerializeField, Min(.05f)] private float minimumStepInterval = .14f;
        private PlayerActionController player;
        private Rigidbody2D body;
        private Vector2 previous;
        private bool sampled, wasGrounded;
        private float stepProgress, lastStep = -10f, airborneSeconds, fallSpeed;

        private void Awake() { player = GetComponent<PlayerActionController>(); body = GetComponent<Rigidbody2D>(); }
        private void OnEnable() => sampled = false;

        private void FixedUpdate()
        {
            var position = body.position;
            bool grounded = player.AudioGrounded;
            if (!sampled || !player.isActiveAndEnabled || !body.simulated || player.IsRespawning ||
                GameStateManager.Current != GameState.Playing || player.IsInConversation)
            {
                ResetSample(position, grounded);
                return;
            }
            Vector2 delta = position - previous;
            previous = position;
            // Respawn / editor repositioning must not produce a landing or a burst of steps.
            if (delta.sqrMagnitude > 4f) { ResetSample(position, grounded); return; }
            if (!grounded)
            {
                airborneSeconds += Time.fixedDeltaTime;
                fallSpeed = Mathf.Max(fallSpeed, -delta.y / Time.fixedDeltaTime, -body.linearVelocityY);
                stepProgress = 0f;
            }
            else
            {
                if (!wasGrounded && airborneSeconds >= .1f && fallSpeed >= .5f)
                    GameEventCenter.RequestSfx(GameplaySfx.JumpLanding);
                airborneSeconds = fallSpeed = 0f;
                float forwardTravel = delta.x * player.WalkDirection;
                if (wasGrounded && player.IsActing && forwardTravel > .001f &&
                    !player.IsJumping && !player.IsWallStopping)
                {
                    float stepDistance = Mathf.Lerp(walkStepDistance, runStepDistance, player.FootstepRunBlend);
                    stepProgress += forwardTravel / stepDistance;
                    if (stepProgress >= 1f && Time.time - lastStep >= minimumStepInterval)
                    {
                        stepProgress %= 1f;
                        lastStep = Time.time;
                        // A dedicated dash cue can be supplied later; ordinary steps remain until then.
                        GameEventCenter.RequestSfx(player.BreakEnabled && player.FootstepRunBlend > 0f ? GameplaySfx.Dash : GameplaySfx.Footstep);
                    }
                }
                else stepProgress = 0f;
            }
            wasGrounded = grounded;
        }

        private void ResetSample(Vector2 position, bool grounded)
        {
            previous = position; wasGrounded = grounded; sampled = true;
            stepProgress = airborneSeconds = fallSpeed = 0f;
        }
    }
}
