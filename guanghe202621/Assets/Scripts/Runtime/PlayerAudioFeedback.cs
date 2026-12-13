using UnityEngine;

namespace LevelKit
{
    /// <summary>Plays footsteps by travelled distance, and one sound per descent or landing.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(PlayerActionController))]
    public sealed class PlayerAudioFeedback : MonoBehaviour
    {
        // Two steps per cycle at the default Walk and Run speeds.
        internal const float DefaultWalkStepDistance = 1.33f;
        private const float LongFallDistance = 4f;
        [SerializeField, Min(.1f)] private float walkStepDistance = DefaultWalkStepDistance;
        [SerializeField, Min(.1f)] private float runStepDistance = .93f;
        [SerializeField, Min(.05f)] private float minimumStepInterval = .14f;
        private PlayerActionController player;
        private Rigidbody2D body;
        private Vector2 previous;
        private bool sampled, wasGrounded, playedLongFall;
        private float fallPeakY;
        private float stepProgress, lastStep = -10f, airborneSeconds, fallSpeed;

        private void Awake() { player = GetComponent<PlayerActionController>(); body = GetComponent<Rigidbody2D>(); }
        private void OnEnable() => sampled = false;

        private void FixedUpdate()
        {
            var position = body.position;
            bool grounded = player.AudioGrounded || MillBattle.HasBladeSupport(player);
            if (!sampled || !player.isActiveAndEnabled || !body.simulated || player.IsPlayingRespawn ||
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
                float downwardSpeed = Mathf.Max(-delta.y / Time.fixedDeltaTime, -body.linearVelocityY);
                fallSpeed = Mathf.Max(fallSpeed, downwardSpeed);
                fallPeakY = Mathf.Max(fallPeakY, position.y);
                if (!playedLongFall && !player.CurrentElevator && downwardSpeed >= .5f &&
                    airborneSeconds >= .1f && fallPeakY - position.y >= LongFallDistance)
                {
                    playedLongFall = true;
                    GameEventCenter.RequestSfx(GameplaySfx.LongFall);
                }
                stepProgress = 0f;
            }
            else
            {
                if (!playedLongFall && !wasGrounded && airborneSeconds >= .1f && fallSpeed >= .5f)
                    GameEventCenter.RequestSfx(GameplaySfx.JumpLanding);
                ResetFall(position.y);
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
            stepProgress = 0f;
            ResetFall(position.y);
        }

        private void ResetFall(float y)
        {
            fallPeakY = y;
            airborneSeconds = fallSpeed = 0f;
            playedLongFall = false;
        }
    }
}
