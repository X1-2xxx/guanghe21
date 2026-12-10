using Spine.Unity;
using UnityEngine;

namespace LevelKit
{
    // The ride owns world movement. Only the visual track changes here.
    [DefaultExecutionOrder(150)]
    [RequireComponent(typeof(SkeletonAnimation))]
    public sealed class PrincessPerformance : MonoBehaviour
    {
        [SerializeField] private MillPrincessRide ride;
        private SkeletonAnimation actor;
        private enum Pose { Unknown, Sleeping, Awake, Riding, Landed }
        private Pose pose;
        internal bool IsSleeping => isActiveAndEnabled && pose == Pose.Sleeping;

        private Vector3 rest, feet, gripOffset;
        private Spine.Bone hand;
        private (Renderer renderer, int layer, int order)[] sorting;
        private bool behindBlades;

        private void Awake()
        {
            actor = GetComponent<SkeletonAnimation>();
            if (ride)
                sorting = System.Array.ConvertAll(ride.Princess.GetComponentsInChildren<Renderer>(true),
                    renderer => (renderer, renderer.sortingLayerID, renderer.sortingOrder));
            rest = transform.localPosition;
            var bounds = transform.parent.GetComponent<SpriteRenderer>().sprite.bounds;
            feet = new Vector3(bounds.center.x, bounds.min.y, rest.z);
        }

        private const float ReachTime = .9f;
        private float swingSpeed = 1f;

        // Sample a separate skeleton so planning the pickup never changes the visible pose.
        internal bool TryGetReach(out Vector3 reach)
        {
            reach = default;
            var data = actor.Skeleton.Data;
            var sample = new Spine.Skeleton(data);
            var palm = sample.FindBone("hand_L");
            if (palm == null || data.FindAnimation("hang") == null) return false;
            var track = new Spine.AnimationState(new Spine.AnimationStateData(data));
            track.SetAnimation(0, "hang", false).TrackTime = ReachTime;
            track.Apply(sample);
            sample.UpdateWorldTransform(Spine.Physics.Reset);
            var point = palm.AppliedPose;
            // Leave room for the small downward swing as the blade passes six o'clock.
            reach = transform.TransformPoint(new Vector3(point.WorldX, point.WorldY, 0f)) + Vector3.up * .5f;
            return true;
        }

        private void LateUpdate()
        {
            if (!ride) return;
            bool hideBehindBlades = ride.PrincessReachedRoof && !ride.FinaleStarted;
            if (hideBehindBlades != behindBlades)
            {
                behindBlades = hideBehindBlades;
                foreach (var entry in sorting)
                {
                    if (!entry.renderer) continue;
                    entry.renderer.sortingLayerID = behindBlades ? SortingLayer.NameToID("Mechanisms") : entry.layer;
                    entry.renderer.sortingOrder = behindBlades ? 2 : entry.order;
                }
            }
            float weight = ride.GripWeight;
            if (weight > 0f && !ride.LeavingBlade && pose == Pose.Riding)
            {
                hand ??= actor.Skeleton.FindBone("hand_L");
                if (hand == null) return;
                var grip = hand.AppliedPose;
                var local = new Vector3(grip.WorldX, grip.WorldY, 0f);
                gripOffset = feet - rest - transform.localRotation * Vector3.Scale(transform.localScale, local);
            }
            // Keep the last grip offset during dismount while the hand lowers.
            transform.localPosition = rest + gripOffset * weight;
        }

        private void Update()
        {
            if (!ride) return;
            if (GameStateManager.Current != GameState.Playing)
            {
                actor.UnscaledTime = false;
                return;
            }
            var host = GamePresentation.PresentationRuntime.Instance;
            var director = host ? host.Director : null;
            // Dialogue freezes physics. Let the performance continue during dialogue only.
            actor.UnscaledTime = director != null && director.WorldPaused;
            bool speaking = director != null && director.EpisodeId == "mill.arrival" &&
                !string.IsNullOrEmpty(director.StepId) && director.StepId != "wake_princess";
            var next = ride.PrincessReachedRoof || ride.LeavingBlade ? Pose.Landed : ride.HasDeparted ? Pose.Riding :
                speaking || (director != null && director.HasCompleted("mill.arrival")) ||
                (pose == Pose.Awake && ride.AwaitingDialogue) ? Pose.Awake : Pose.Sleeping;
            if (next == Pose.Riding && pose != Pose.Riding)
            {
                float swing = actor.Skeleton.Data.FindAnimation("hang").Duration - ReachTime;
                swingSpeed = Mathf.Clamp(swing / Mathf.Max(.01f, ride.RideSecondsLeft), .5f, 1.5f);
            }
            actor.timeScale = ride.Boarding ? ReachTime / MillPrincessRide.BoardSeconds :
                next == Pose.Riding ? swingSpeed : 1f;
            if (pose == next) return;

            var state = actor.AnimationState;
            if (next == Pose.Sleeping) state.SetAnimation(0, "sleep", true);
            else if (next == Pose.Riding) state.SetAnimation(0, "hang", false);
            else if (next == Pose.Awake && pose == Pose.Sleeping)
            {
                state.SetAnimation(0, "wakeup", false);
                state.AddAnimation(0, "Idle", true, 0f);
            }
            else state.SetAnimation(0, "Idle", true);
            pose = next;
        }
    }
}
