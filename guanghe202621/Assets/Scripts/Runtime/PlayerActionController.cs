using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Events;
using Spine.Unity;

namespace LevelKit
{
    [DefaultExecutionOrder(-20), DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody2D), typeof(CapsuleCollider2D), typeof(SpriteRenderer))]
    [AddComponentMenu("Level Kit/Player Action Controller")]
    public sealed partial class PlayerActionController : MonoBehaviour
    {
        public enum WallStopReason { ObstacleTooHigh, SlopeTooSteep, ClearanceBlocked, JumpBlockedOverhead, JumpLandingTooSmall }
        private enum Reaction { None, WallStop, CliffFall, Respawn }

        [SerializeField] private Camera levelCamera;
        [SerializeField] private GameObject dialogueBox;
        [SerializeField] private Campfire initialCampfire;
        [SerializeField, Min(0.1f)] private float moveSpeed = 2.5f;
        [SerializeField, Min(1f)] private float runSpeedMultiplier = 1.12f;
        [SerializeField, Min(0.1f)] private float dialogueSeconds = 1.2f;
        [SerializeField, Range(0.15f, 0.6f)] private float doubleClickSeconds = 0.28f;
        [Header("Character Visual")]
        [SerializeField] private SkeletonRenderer spineVisual;
        [SerializeField] private Animator animator;
        [SerializeField, Min(0.1f)] private float runAfterWalkDistance = 1.5f;
        [Tooltip("Whether the unflipped character artwork faces right.")]
        [SerializeField] private bool spriteFacesRight = true;
        [Header("Traversal")]
        [SerializeField, Min(0f)] private float stepHeight = 0.4f;
        [SerializeField, Range(1f, 80f)] private float maxSlopeAngle = 30f;
        [SerializeField, Min(0f)] private float jumpHeight = 0.8f;
        [Header("Wall Reaction")]
        [SerializeField, Min(0f)] private float wallBounceDistance = 0.3f;
        [SerializeField, Min(0.02f)] private float wallBounceSeconds = 0.18f;
        [SerializeField] private UnityEvent<WallStopReason> onWallStopped = new UnityEvent<WallStopReason>();
        private bool jumpEnabled;
        private bool breakEnabled;

        private static readonly int RunningParameter = Animator.StringToHash("isRunning");
        private static readonly int RunState = Animator.StringToHash("Base Layer.Run");
        private static readonly int MovingParameter = Animator.StringToHash("isMoving");
        private static readonly int JumpingParameter = Animator.StringToHash("isJumping");
        private static readonly int FallingParameter = Animator.StringToHash("isFalling");
        private static readonly int RespawnParameter = Animator.StringToHash("respawn");
        private static readonly int WallStopParameter = Animator.StringToHash("wallStop");
        private static readonly int OpeningFallParameter = Animator.StringToHash("openingFall");
        private const float SpawnLift = 0.02f;
        private const float RunSpeedBlendSeconds = 0.16f;
        private const float LanceThrustFadeIn = .05f;
        private const float LanceThrustFadeOut = .12f;

        private Rigidbody2D body;
        private CapsuleCollider2D hitbox;
        private PlayerTraversal traversal;
        private SpriteRenderer visual;
        private PlayerSpeechBubble speechBubble;
        private bool hasMovingParameter;
        private bool hasRunningParameter;
        private bool hadFlatRunupSupport;
        private bool enteredRunAnimation;
        private bool runForPresentation;
        private float walkedDistance;
        private float runSpeedBlend;
        private Spine.Animation lanceThrust;
        private float lanceThrustTime;
        private bool HasReachedRunDistance => walkedDistance >= runAfterWalkDistance;
        private bool CanRun => runForPresentation || HasReachedRunDistance;
        internal float FootstepRunBlend => runForPresentation ? 1f : runSpeedBlend;
        private bool hasJumpingParameter;
        private bool hasFallingParameter;
        private bool hasRespawnParameter;
        private bool hasWallStopParameter;
        private bool hasOpeningFallParameter;
        private Reaction reaction;
        private float reactionRemaining;
        private float bounceElapsed;
        private float bounceStartX;
        private int bounceDirection;
        private Campfire checkpoint;
        private Vector2 returnPosition;
        private Vector2 lastPosition;
        private CameraRegion activeCameraRegion;
        private CameraRegion scrollingCameraRegion;
        internal Transform CurrentRoomView => activeCameraRegion ? activeCameraRegion.Center : null;
        internal ElevatorPlatform CurrentElevator { get; set; }
        internal event Action<Vector2> ReturnedToCheckpoint;
        internal event Action<Vector2> RespawnedAtCheckpoint;
        private Camera movingCamera;
        private Transform activeCameraCenter;
        private bool atticCameraSelected;
        private bool millRoofCameraSelected;
        internal bool KeepingAtticMidground { get; private set; }
        internal float RoomCameraSize => defaultRoomCameraSize;
        internal float CurrentCameraRegionSize => activeCameraRegion && activeCameraRegion.OrthographicSize > 0f
            ? activeCameraRegion.OrthographicSize : RoomCameraSize;
        private Vector3 cameraStart;
        private Vector3 cameraDestination;
        private float defaultRoomCameraSize, cameraStartSize, cameraDestinationSize;
        private float cameraDuration;
        private float cameraElapsed;
        private int facing = 1;
        private int walkDirection;
        private int leftClickFrame = -1;
        private int rightClickFrame = -1;
        private double lastPlayerClick = double.NegativeInfinity;
        private double dialogueDeadline = double.PositiveInfinity;

        public bool IsActing { get; private set; }
        public bool JumpEnabled => jumpEnabled;
        public bool BreakEnabled => breakEnabled;
        internal bool CanUseRunImpact => BreakEnabled && IsActing && !IsInConversation &&
                                         reaction == Reaction.None && CanRun && enteredRunAnimation;
        public bool IsInConversation { get; private set; }
        public bool IsJumping => traversal != null && traversal.IsJumping;
        private float leftScreenAt = -1f;
        public bool IsRespawning => reaction == Reaction.CliffFall || reaction == Reaction.Respawn;
        internal bool IsPlayingRespawn => reaction == Reaction.Respawn;
        public bool IsWallStopping => reaction == Reaction.WallStop;
        internal int ConsecutiveBedBounces => traversal != null ? traversal.ConsecutiveBedBounces : 0;
        public WallStopReason LastWallStopReason { get; private set; }
        public UnityEvent<WallStopReason> OnWallStopped => onWallStopped;
        internal int WalkDirection => walkDirection;
        internal bool IsGameplayCameraMoving => movingCamera != null;
        internal float StepHeight => stepHeight;
        // Queries only: no actor movement, input, ability changes or physics stepping.
        public bool CanWalkAcrossForPresentation(Rect span, float groundY)
        {
            var probeBody = GetComponent<Rigidbody2D>();
            var probeCapsule = GetComponent<CapsuleCollider2D>();
            return new PlayerTraversal(this, probeBody, probeCapsule, maxSlopeAngle).CanTraverseSpan(span, groundY, stepHeight);
        }
        internal bool AudioGrounded => traversal != null && traversal.AudioGrounded;
        internal bool HasLandedForPresentation => traversal != null && traversal.HasSettledSupport;
        private int conversationInputFrame = -1;
        private int gameplaySpaceFrame = -1;

        private static bool StoryOwnsSpace()
        {
            var director = GamePresentation.PresentationRuntime.Instance?.Director;
            return MillBattle.PlayingIntroduction ||
                (director != null && (director.Active || director.HasPendingEpisodes));
        }
        internal bool ConversationBlocksInput => IsInConversation || conversationInputFrame == Time.frameCount;
        internal void UnlockJump() => jumpEnabled = true;
        internal void UnlockBreak() => breakEnabled = true;
        public event Action<bool> ActionChanged;
        internal bool ConsumedLeftClick => leftClickFrame == Time.frameCount;
        internal bool ConsumedRightClick => rightClickFrame == Time.frameCount;

        private void Awake()
        {
            var camera = levelCamera ? levelCamera : Camera.main;
            if (camera) defaultRoomCameraSize = camera.orthographicSize;
            CameraViewportParticleAnchor.EnsureFor(camera);
            body = GetComponent<Rigidbody2D>();
            hitbox = GetComponent<CapsuleCollider2D>();
            if (dialogueBox)
            {
                speechBubble = dialogueBox.GetComponent<PlayerSpeechBubble>();
                if (speechBubble) speechBubble.Initialize(this, hitbox, levelCamera);
            }
            visual = GetComponent<SpriteRenderer>();
            if (!spineVisual) spineVisual = GetComponentInChildren<SkeletonRenderer>(true);
            if (!animator && spineVisual) animator = spineVisual.GetComponent<Animator>();
            if (!animator) animator = GetComponent<Animator>();
            if (animator && animator.runtimeAnimatorController)
            {
                foreach (var parameter in animator.parameters)
                {
                    if (parameter.type == AnimatorControllerParameterType.Bool)
                    {
                        if (parameter.nameHash == MovingParameter) hasMovingParameter = true;
                        if (parameter.nameHash == RunningParameter) hasRunningParameter = true;
                        if (parameter.nameHash == JumpingParameter) hasJumpingParameter = true;
                        if (parameter.nameHash == FallingParameter) hasFallingParameter = true;
                        if (parameter.nameHash == OpeningFallParameter) hasOpeningFallParameter = true;
                    }
                    else if (parameter.type == AnimatorControllerParameterType.Trigger)
                    {
                        if (parameter.nameHash == RespawnParameter) hasRespawnParameter = true;
                        if (parameter.nameHash == WallStopParameter) hasWallStopParameter = true;
                    }
                }
                SetWalkingAnimation(false);
            }

            traversal = new PlayerTraversal(this, body, hitbox, maxSlopeAngle);
            if (!GetComponent<PlayerAudioFeedback>()) gameObject.AddComponent<PlayerAudioFeedback>();
            fallPeak = body.position.y;
            lastPosition = returnPosition = body.position;
            bool flipped = spineVisual ? spineVisual.initialFlipX : visual.flipX;
            facing = flipped == spriteFacesRight ? -1 : 1;
            if (initialCampfire && initialCampfire.gameObject.scene == gameObject.scene)
                SetCheckpoint(initialCampfire, snapCamera: true);
            HideDialogue();
        }

        private void OnEnable()
        {
            activeCameraRegion = null;
            if (spineVisual)
            {
                spineVisual.OnRebuild += OnSpineRebuild;
                spineVisual.UpdateLocal += ApplyLanceThrust;
            }
            ApplyFacing();
        }

        private void Start() => UpdateCameraRegion(body.position, snap: true, force: true);

        private void Update()
        {
            if (lanceThrust != null)
            {
                lanceThrustTime += Time.deltaTime;
                if (lanceThrustTime >= lanceThrust.Duration) lanceThrust = null;
            }

            if (LevelGameFlow.BlocksGameplayInput(this) || GamePresentation.PresentationEvents.BlocksInput) return;
            var now = Time.unscaledTimeAsDouble;
            if (now >= dialogueDeadline) HideDialogue();
            if (ConversationBlocksInput) return;

            var mouse = Mouse.current;
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.rKey.wasPressedThisFrame && GamePresentation.PresentationEvents.CheckpointResetAvailable)
            {
                TryReturnToCheckpoint();
                return;
            }
            if (reaction != Reaction.None) return;
            bool overUi = LevelGameFlow.PointerOverUi(this);
            bool left = !overUi && mouse != null && mouse.leftButton.wasPressedThisFrame;
            bool right = !overUi && mouse != null && mouse.rightButton.wasPressedThisFrame;
            bool overPlayer = false;
            if (mouse != null && TryGetPointer(mouse.position.ReadValue(), out var pointer))
            {
                if (!IsActing && !overUi) FacePointer(pointer.x);
                overPlayer = (left || right) && hitbox.OverlapPoint(pointer);
            }
            if (left && overPlayer) leftClickFrame = Time.frameCount;
            if (right && overPlayer) rightClickFrame = Time.frameCount;
            if (left && !overPlayer) lastPlayerClick = double.NegativeInfinity;

            if (left && overPlayer && GamePresentation.PresentationEvents.CheckpointResetAvailable)
            {
                if (now - lastPlayerClick <= doubleClickSeconds)
                {
                    TryReturnToCheckpoint();
                    return;
                }
                lastPlayerClick = now;
            }
            else if (!GamePresentation.PresentationEvents.CheckpointResetAvailable) lastPlayerClick = double.NegativeInfinity;

            if (GamePresentation.PresentationEvents.ResetOnly) return;
            if (keyboard != null && keyboard.spaceKey.wasPressedThisFrame && !StoryOwnsSpace())
                gameplaySpaceFrame = Time.frameCount;
            else if (IsActing && left && overPlayer)
                StopWithFeedback(now, GamePresentation.PlayEvent.StopByClick);
            else if (!IsActing && right && overPlayer)
            {
                ShowDialogue(now);
                if (GamePresentation.PresentationRuntime.Instance)
                    GamePresentation.PresentationRuntime.Instance.PlayBark("player_inspect", this);
            }
        }

        [SerializeField, InspectorName("免摔区域（世界坐标）")] private Rect safeDropArea;
        private const float RunDropTolerance = .5f;
        private float fallPeak;
        private float? runDropPeak;
        internal bool HasFootSupport => MillBattle.HasBladeSupport(this) || (traversal != null && traversal.StandingOn());
        internal bool StandingOn(Collider2D surface) => surface && traversal != null && traversal.StandingOn(surface);

        internal bool CanRideWindmill => reaction == Reaction.None && !IsInConversation && body.simulated &&
            traversal.CanRideBlade && !LevelGameFlow.BlocksGameplayInput(this, ignoreUiInteraction: true);

        internal void FollowWindmillSupport(Rigidbody2D support, Vector2 velocity, Vector2 normal)
        {
            if (CanRideWindmill) traversal.FollowRotatingSupport(support, velocity, normal);
        }

        internal void LeaveWindmillBlade(Vector2 velocity) => traversal.LeaveBlade(velocity);

        internal static bool FellTooFar(ref float peak, float y, bool supported)
        {
            // Check the landing sample before clearing the fall or activating a new checkpoint.
            bool fatal = peak - y > 12f;
            if (supported || y > peak || fatal) peak = y;
            return fatal;
        }

        private void FixedUpdate()
        {
            if (reaction == Reaction.CliffFall) return; // Keep gravity and the last room camera.
            if (LevelGameFlow.BlocksGameplayInput(this))
            {
                hadFlatRunupSupport = false;
                return;
            }
            traversal.BeginPhysicsStep();
            MillBattle.UpdateRoofLanding(this);
            Vector2 position = body.position;
            bool supported = body.simulated && HasFootSupport;
            if (IsRespawning || CurrentElevator || !body.simulated || safeDropArea.Contains(position))
                fallPeak = position.y;
            else if (FellTooFar(ref fallPeak, position.y, position.y < fallPeak && supported))
            {
                Die();
                return;
            }
            Vector2 travel = position - lastPosition;
            if (IsInConversation)
            {
                SetFallingAnimation(false);
                body.linearVelocityX = 0f;
                return;
            }
            UpdateCheckpoint(lastPosition, position);
            UpdateCameraRegion(position);
            lastPosition = position;

            if (reaction != Reaction.None)
            {
                SetFallingAnimation(false);
                AdvanceReaction(Time.fixedDeltaTime);
                SetWalkingAnimation(false);
                return;
            }

            float deltaTime = Time.fixedDeltaTime;
            // MovePosition drives scripted jumps, so sample displacement as well as Rigidbody velocity.
            float verticalSpeed = body.linearVelocityY;
            bool descending = verticalSpeed < -.05f ||
                              (Mathf.Abs(verticalSpeed) <= .05f && travel.y < -.05f * deltaTime);
            bool slidingDownSlope = IsActing && traversal.IsSlidingDownSteepSlope(walkDirection);
            bool naturalDescent = IsActing && body.simulated && !IsJumping && !CurrentElevator;
            float drop = 0f;
            if (naturalDescent)
            {
                float peak = Mathf.Max(runDropPeak ?? position.y - travel.y, position.y);
                drop = peak - position.y;
                runDropPeak = supported && !slidingDownSlope ? position.y : peak;
            }
            else runDropPeak = null;

            bool keepRunning = naturalDescent && CanRun && drop <= RunDropTolerance;
            SetFallingAnimation(body.simulated && descending && !supported && !keepRunning);
            RecordRunAnimation();
            traversal.UpdateAirborneState();
            if (traversal.UpdateBedBounce())
            {
                if (!CanRun) ResetRunup();
                traversal.TryBedBounceImpact(deltaTime);
                SetWalkingAnimation(IsActing);
                return;
            }

            // Preserve a completed runup over shallow ledges, including a brief steep contact at the edge.
            if ((slidingDownSlope && !CanRun) || (naturalDescent && drop > RunDropTolerance && !runForPresentation))
                ResetRunup();

            bool hasFlatRunupSupport = false;
            if (IsActing && hasRunningParameter && !CanRun && !slidingDownSlope)
            {
                hasFlatRunupSupport = traversal.HasFlatRunupSupport(walkDirection, moveSpeed * deltaTime);
                if (!hasFlatRunupSupport)
                    ResetRunup();
                else if (hadFlatRunupSupport)
                    walkedDistance += Mathf.Max(0f, travel.x * walkDirection);
            }

            if (CanRun && !runForPresentation)
                runSpeedBlend = Mathf.MoveTowards(runSpeedBlend, 1f, deltaTime / RunSpeedBlendSeconds);
            if (IsActing)
            {
                float speed = moveSpeed * Mathf.Lerp(1f, runSpeedMultiplier, runSpeedBlend);
                traversal.Tick(walkDirection, speed, stepHeight, jumpEnabled ? jumpHeight : 0f, deltaTime);
            }
            else if (!traversal.KeepBladeMomentumInAir())
                body.linearVelocityX = 0f;

            hadFlatRunupSupport = hasFlatRunupSupport && IsActing && reaction == Reaction.None && !traversal.IsJumping;
            SetWalkingAnimation(IsActing && reaction == Reaction.None);
        }

        private void OnDisable()
        {
            if (spineVisual)
            {
                spineVisual.OnRebuild -= OnSpineRebuild;
                spineVisual.UpdateLocal -= ApplyLanceThrust;
            }
            if (body) StopWalking();
            traversal?.ResetBedBounceChain();
            HideDialogue();
            movingCamera = null;
            scrollingCameraRegion = activeCameraRegion = null;
        }

        private void StopWithFeedback(double now, GamePresentation.PlayEvent reason)
        {
            StopWalking();
            ShowDialogue(now);
            GamePresentation.PresentationEvents.Report(reason, this);
        }

        private void LateUpdate()
        {
            if (reaction == Reaction.CliffFall) { TickCliffFall(); return; }
            // Check again after checkpoint and mill scripts have had a chance to queue a story.
            // A press belongs only to this frame and cannot carry over from the last dialogue.
            if (gameplaySpaceFrame == Time.frameCount && !StoryOwnsSpace() &&
                !ConversationBlocksInput && reaction == Reaction.None && !LevelGameFlow.BlocksGameplayInput(this))
            {
                if (IsActing)
                    StopWithFeedback(Time.unscaledTimeAsDouble, GamePresentation.PlayEvent.StopBySpace);
                else
                {
                    walkDirection = facing;
                    HideDialogue();
                    SetActing(true);
                    GamePresentation.PresentationEvents.Report(GamePresentation.PlayEvent.RunStarted, this);
                }
            }

            if (!GamePresentation.PresentationEvents.CameraOwned)
            {
                float deltaTime = millRoofCameraSelected && GameStateManager.Current == GameState.Playing
                    ? Time.unscaledDeltaTime : Time.deltaTime;
                AdvanceCamera(deltaTime);
            }
        }

        private void AdvanceCamera(float deltaTime)
        {
            if (scrollingCameraRegion && deltaTime > 0f)
            {
                var view = levelCamera ? levelCamera : Camera.main;
                if (view)
                {
                    Vector2 center = transform.position + transform.TransformVector(hitbox.offset);
                    Vector2 focus = scrollingCameraRegion.ScrollFocus(center);
                    Vector3 position = view.transform.position;
                    position.x = Mathf.Lerp(position.x, focus.x, 1f - Mathf.Exp(-14f * deltaTime));
                    if (movingCamera) cameraDestination.y = focus.y;
                    else position.y = Mathf.Lerp(position.y, focus.y, 1f - Mathf.Exp(-5f * deltaTime));
                    view.transform.position = position;
                }
            }
            if (!movingCamera) return;
            cameraElapsed += CurrentElevator ? deltaTime * 2f : deltaTime;
            float progress = Mathf.Clamp01(cameraElapsed / cameraDuration);
            float blend = Mathf.SmoothStep(0f, 1f, progress);
            Vector3 positionAtTime = Vector3.Lerp(cameraStart, cameraDestination, blend);
            if (scrollingCameraRegion) positionAtTime.x = movingCamera.transform.position.x;
            movingCamera.transform.position = positionAtTime;
            if (cameraDestinationSize > 0f)
                movingCamera.orthographicSize = Mathf.Lerp(cameraStartSize, cameraDestinationSize, blend);
            if (progress >= 1f)
            {
                movingCamera = null;
                KeepingAtticMidground = atticCameraSelected;
            }
        }

        private bool TryGetPointer(Vector2 screenPosition, out Vector2 worldPosition)
        {
            worldPosition = default;
            var view = levelCamera ? levelCamera : Camera.main;
            if (!view) return false;
            var ray = view.ScreenPointToRay(screenPosition);
            var plane = new Plane(Vector3.forward, transform.position);
            if (!plane.Raycast(ray, out float distance)) return false;
            worldPosition = ray.GetPoint(distance);
            return true;
        }

        private void FacePointer(float pointerX)
        {
            float offset = pointerX - body.position.x;
            if (Mathf.Abs(offset) < 0.025f) return;
            int nextFacing = offset > 0f ? 1 : -1;
            if (nextFacing != facing) GamePresentation.PresentationEvents.Report(GamePresentation.PlayEvent.Turned, this);
            facing = nextFacing;
            ApplyFacing();
        }

        private void OnSpineRebuild(ISkeletonRenderer renderer)
        {
            lanceThrust = null;
            ApplyFacing();
        }

        internal void PlayLanceThrust()
        {
            var skeleton = spineVisual ? spineVisual.Skeleton : null;
            lanceThrust = skeleton?.Data.FindAnimation("LanceThrust");
            lanceThrustTime = 0f;
        }

        private void ApplyLanceThrust(ISkeletonRenderer renderer)
        {
            if (lanceThrust == null) return;

            float fadeIn = Mathf.SmoothStep(0f, 1f, lanceThrustTime / LanceThrustFadeIn);
            float fadeOut = Mathf.SmoothStep(0f, 1f, (lanceThrust.Duration - lanceThrustTime) / LanceThrustFadeOut);
            lanceThrust.Apply(renderer.Skeleton, 0f, lanceThrustTime, loop: false, events: null,
                alpha: Mathf.Min(fadeIn, fadeOut), from: Spine.MixFrom.Current, add: false, mixOut: false, appliedPose: false);
        }

        private void ApplyFacing()
        {
            bool flip = spriteFacesRight ? facing < 0 : facing > 0;
            if (visual) visual.flipX = flip;
            var skeleton = spineVisual ? spineVisual.skeleton : null;
            if (skeleton != null)
                skeleton.ScaleX = Mathf.Abs(skeleton.ScaleX) * (flip ? -1f : 1f);
        }

        private void UpdateCheckpoint(Vector2 from, Vector2 to)
        {
            if (!hitbox.isActiveAndEnabled || !body.simulated) return;
            var bounds = hitbox.bounds;
            Vector2 toFeet = new Vector2(bounds.center.x, bounds.min.y);
            Vector2 fromFeet = toFeet + from - to;
            // The first mill landing uses exactly the normal ignition, save and respawn path.
            var landing = MillBattle.FirstLanding(this, toFeet);
            if (landing)
            {
                if (landing != checkpoint) SetCheckpoint(landing);
                return;
            }
            Campfire reached = null;
            float latest = -1f, nearest = float.PositiveInfinity;
            foreach (var campfire in Campfire.InScene)
            {
                if (!campfire || campfire.gameObject.scene != gameObject.scene) continue;
                if (MillBattle.AwaitingLanding(campfire)) continue;
                Vector2 marker = campfire.Position;
                if (!Campfire.HasReachedCenter(fromFeet, toFeet, marker, campfire.ReachRadius, out float progress)) continue;
                float distance = Mathf.Abs(toFeet.x - marker.x);
                if (progress < latest || (progress == latest && distance >= nearest)) continue;
                reached = campfire; latest = progress; nearest = distance;
            }
            if (reached && reached != checkpoint) SetCheckpoint(reached);
        }

        private void SetCheckpoint(Campfire campfire, bool snapCamera = false)
        {
            bool ignites = !campfire.IsCurrent;
            if (checkpoint) checkpoint.SetCurrent(false);
            checkpoint = campfire;
            checkpoint.SetCurrent(true);
            returnPosition = campfire.Position + Vector2.up * SpawnLift;
            MoveCameraToCheckpoint(snapCamera);
            // Only an actual ignition stops active movement. The opening checkpoint remains exempt.
            if (ignites && !snapCamera && campfire != initialCampfire) StopForPresentation();
            if (!snapCamera) GamePresentation.PresentationEvents.Report(GamePresentation.PlayEvent.CheckpointReached, this, campfire);
        }

        private Bounds CameraRegionBodyBounds(Vector2 position)
        {
            var bounds = hitbox ? hitbox.bounds : new Bounds();
            // Rebuild the center from the requested physics position: after checkpoint recovery,
            // collider bounds can still describe the previous position until physics synchronizes.
            Vector2 center = position + (hitbox ? (Vector2)transform.TransformVector(hitbox.offset) : Vector2.zero);
            bounds.center = new Vector3(center.x, center.y, transform.position.z);
            return bounds;
        }

        private void UpdateCameraRegion(Vector2 position, bool snap = false, bool force = false, float minimumSeconds = 0f)
        {
            if (!force && (GamePresentation.PresentationEvents.CameraOwned || GamePresentation.PresentationEvents.BlocksInput)) return;
            var bounds = CameraRegionBodyBounds(position);
            var region = CameraRegion.Select(gameObject.scene, bounds, snap ? null : activeCameraRegion);
            if (region) activeCameraRegion = region;
            var feet = new Vector2(bounds.center.x, bounds.min.y);
            if (MillBattle.TryGetAtticView(this, feet, out var focus, out float size, out bool roofCloseup))
            {
                scrollingCameraRegion = null;
                var view = levelCamera ? levelCamera : Camera.main;
                if (!view) return;
                if (roofCloseup) size = defaultRoomCameraSize;
                bool sameDestination = ((Vector2)cameraDestination - focus).sqrMagnitude < .0001f &&
                    Mathf.Approximately(cameraDestinationSize, size);
                bool alreadyFramed = Mathf.Approximately(view.orthographicSize, size) &&
                    ((Vector2)view.transform.position - focus).sqrMagnitude < .0001f;
                if (!snap && atticCameraSelected && millRoofCameraSelected == roofCloseup &&
                    (alreadyFramed || (movingCamera && sameDestination))) return;
                atticCameraSelected = KeepingAtticMidground = true;
                millRoofCameraSelected = roofCloseup;
                FrameCamera(view, focus, size, Mathf.Max(minimumSeconds, roofCloseup ? .45f : .8f), snap);
                return;
            }
            bool leavingAttic = atticCameraSelected;
            atticCameraSelected = millRoofCameraSelected = false;
            if (leavingAttic) activeCameraCenter = null;
            if (!region && leavingAttic) region = activeCameraRegion;
            var scroll = CameraRegion.SelectScroll(gameObject.scene, bounds.center.x, region, scrollingCameraRegion);
            if (scroll)
            {
                if (scrollingCameraRegion == scroll && !snap) return;
                var view = levelCamera ? levelCamera : Camera.main;
                if (!view) return;
                scrollingCameraRegion = scroll;
                activeCameraCenter = null;
                Vector2 scrollFocus = scroll.ScrollFocus(bounds.center);
                if (!snap) scrollFocus.x = view.transform.position.x;
                FrameCamera(view, scrollFocus, defaultRoomCameraSize, Mathf.Max(minimumSeconds, scroll.TransitionSeconds), snap);
                return;
            }
            if (scrollingCameraRegion) activeCameraCenter = null;
            scrollingCameraRegion = null;
            if (!region) return; // Gaps retain the last valid view instead of guessing a side of an old gate.
            float regionSize = region.OrthographicSize > 0f ? region.OrthographicSize : defaultRoomCameraSize;
            MoveCameraView(region.Center, Mathf.Max(minimumSeconds, region.TransitionSeconds), snap, regionSize);
        }

        private void MoveCameraToCheckpoint(bool snap)
            => UpdateCameraRegion(snap ? returnPosition : body.position, snap, force: true);

        private void MoveCameraView(Transform center, float seconds, bool snap = false, float size = 0f)
        {
            var view = levelCamera ? levelCamera : Camera.main;
            if (!view || !center) return;
            float currentTargetSize = movingCamera ? cameraDestinationSize : view.orthographicSize;
            if (!snap && activeCameraCenter == center &&
                (size <= 0f || Mathf.Approximately(currentTargetSize, size))) return;
            activeCameraCenter = center;
            FrameCamera(view, center.position, size, seconds, snap);
        }

        private void FrameCamera(Camera view, Vector2 focus, float size, float seconds, bool snap)
        {
            cameraDestination = new Vector3(focus.x, focus.y, view.transform.position.z);
            cameraDestinationSize = size;
            bool zooming = size > 0f && !Mathf.Approximately(view.orthographicSize, size);
            if (snap || seconds <= 0f || (!zooming && (view.transform.position - cameraDestination).sqrMagnitude < .0001f))
            {
                movingCamera = null;
                view.transform.position = cameraDestination;
                if (zooming) view.orthographicSize = size;
                KeepingAtticMidground = atticCameraSelected;
                return;
            }
            cameraStart = view.transform.position;
            cameraStartSize = view.orthographicSize;
            cameraElapsed = 0f;
            cameraDuration = seconds;
            movingCamera = view;
        }

        internal void EnterNarrativeCamera(Transform center, float moveSeconds = .8f)
        {
            scrollingCameraRegion = null;
            MoveCameraView(center, moveSeconds);
        }

        internal void RefreshCameraRegion(float minimumSeconds = 0f)
            => UpdateCameraRegion(body.position, force: true, minimumSeconds: minimumSeconds);

        // Keyboard, double-click and the HUD use one recovery path and the same story gates.
        public bool TryReturnToCheckpoint(bool fromUi = false, bool resetBlocks = false)
        {
            if (!isActiveAndEnabled || !body || !body.simulated || IsRespawning ||
                ConversationBlocksInput || GamePresentation.PresentationEvents.BlocksInput ||
                !GamePresentation.PresentationEvents.CheckpointResetAvailable ||
                LevelGameFlow.BlocksGameplayInput(this, ignoreUiInteraction: fromUi)) return false;
            float distanceFromCheckpoint = Vector2.Distance(body.position, returnPosition);
            if (resetBlocks) BlockManipulation.ResetSceneBlocks(gameObject.scene);
            ReturnToCheckpoint(manual: true);
            GamePresentation.PresentationEvents.Report(GamePresentation.PlayEvent.CheckpointReset, this, value: distanceFromCheckpoint);
            return true;
        }

        private void ReturnToCheckpoint(bool manual = false)
        {
            StopWalking();
            traversal?.ResetBedBounceChain();
            HideDialogue();
            lastPlayerClick = double.NegativeInfinity;
            body.position = returnPosition;
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
            fallPeak = returnPosition.y;
            lastPosition = returnPosition;
            if (CurrentElevator) CurrentElevator.ResetForCheckpointReturn(this, returnPosition);
            ReturnedToCheckpoint?.Invoke(returnPosition);
            if (!manual)
            {
                RespawnedAtCheckpoint?.Invoke(returnPosition);
                GameEventCenter.RequestSfx(GameplaySfx.CheckpointRespawn);
            }
            movingCamera = null;
            activeCameraRegion = null;
            MoveCameraToCheckpoint(snap: true);
            if (TriggerAnimation(RespawnParameter, hasRespawnParameter))
            {
                reaction = Reaction.Respawn;
                reactionRemaining = AnimationSeconds("Respawn", 1.1f);
                SetActing(true);
            }
        }

        internal void Die()
        {
            if (IsRespawning) return;
            var story = GamePresentation.PresentationRuntime.Instance;
            if (story && story.BeginLeftCliffFall(this, body.position))
            {
                leftScreenAt = -1f;
                reaction = Reaction.CliffFall;
                return;
            }
            ReturnToCheckpoint();
        }

        private void TickCliffFall()
        {
            if (GameStateManager.Current != GameState.Playing) return;
            var camera = levelCamera ? levelCamera : Camera.main;
            Bounds bounds = hitbox.bounds;
            var art = spineVisual ? spineVisual.GetComponent<Renderer>() : visual;
            if (art && art.enabled) bounds.Encapsulate(art.bounds);
            if (camera && GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(camera), bounds))
            {
                leftScreenAt = -1f;
                return;
            }
            if (leftScreenAt < 0f) leftScreenAt = Time.time;
            if (Time.time - leftScreenAt >= .5f)
            {
                if (initialCampfire && checkpoint != initialCampfire)
                    SetCheckpoint(initialCampfire, snapCamera: true);
                ReturnToCheckpoint();
            }
        }

        internal void SetOpeningWalking(int direction, bool moving)
        {
            facing = direction < 0 ? -1 : 1;
            ApplyFacing();
            if (moving)
            {
                SetActing(true);
                SetWalkingAnimation(true);
            }
            else StopWalking();
        }

        internal void FinishOpeningAt(Vector2 position)
        {
            StopWalking();
            body.position = position;
            body.linearVelocity = Vector2.zero;
            fallPeak = position.y;
            lastPosition = position;
            activeCameraRegion = null;
        }
        // 仅供主线演出调用；沿用原来的行走和碰撞，不改写寻路、速度或角色能力。
        public void RunForPresentation(int direction)
        {
            StopWalking(preserveVerticalVelocity: true); EndConversation(); facing = walkDirection = direction >= 0 ? 1 : -1;
            runForPresentation = true;
            ApplyFacing(); HideDialogue(); SetActing(true);
        }
        public void StopForPresentation() { StopWalking(preserveVerticalVelocity: true); HideDialogue(); }

        // Scoped to the opening story: ordinary falls and jumps never set this parameter.
        internal void BeginOpeningPitFall()
        {
            StopForPresentation();
            SetOpeningFallAnimation(true);
        }

        internal float PlayOpeningPitLandingImpact()
        {
            StopForPresentation();
            // Reuse only the visible WallStop animation; HitWall would also push the body backwards.
            return TriggerAnimation(WallStopParameter, hasWallStopParameter) ? AnimationSeconds("WallStop", 1f) : 0f;
        }

        internal void CancelOpeningPitAnimation() => SetOpeningFallAnimation(false);

        private void SetOpeningFallAnimation(bool falling)
        {
            if (!hasOpeningFallParameter || !animator || !animator.isActiveAndEnabled ||
                !animator.isInitialized || !animator.runtimeAnimatorController) return;
            if (animator.GetBool(OpeningFallParameter) != falling) animator.SetBool(OpeningFallParameter, falling);
        }
        public void HideLegacySpeechForPresentation() => HideDialogue();
        // 镜头演出使用原关卡当前相机目标，返回后清理旧插值，避免镜头再次跳走。
        public bool TryGetPresentationCameraPosition(out Vector3 position)
        {
            var view = levelCamera ? levelCamera : Camera.main;
            position = view ? view.transform.position : Vector3.zero;
            if (atticCameraSelected)
            {
                position = cameraDestination;
                return true;
            }
            if (!activeCameraCenter) return false;
            position.x = activeCameraCenter.position.x; position.y = activeCameraCenter.position.y;
            return true;
        }
        public void FinishPresentationCamera()
        {
            movingCamera = null;
            if (millRoofCameraSelected) RefreshCameraRegion();
        }

        internal bool BeginConversation()
        {
            if (!isActiveAndEnabled || IsInConversation || reaction != Reaction.None) return false;
            IsInConversation = true;
            StopWalking(preserveVerticalVelocity: true);
            HideDialogue();
            return true;
        }

        internal void EndConversation()
        {
            IsInConversation = false;
            conversationInputFrame = Time.frameCount;
        }

        internal void StopOnBed()
        {
            StopWalking();
            body.linearVelocity = Vector2.zero;
            ShowDialogue(Time.unscaledTimeAsDouble);
            if (GamePresentation.PresentationRuntime.Instance)
                GamePresentation.PresentationRuntime.Instance.PlayBark("bed_rest", this);
        }

        internal void BounceFromBed(Vector2 velocity)
        {
            if (reaction == Reaction.None && isActiveAndEnabled && body && body.simulated && body.bodyType == RigidbodyType2D.Dynamic)
            {
                traversal.BounceFromBed(velocity);
                GamePresentation.PresentationEvents.Report(GamePresentation.PlayEvent.Bounced, this);
            }
        }

        internal bool TryLaunchUpwards(float speed, Component source = null)
        {
            if (reaction != Reaction.None || !isActiveAndEnabled || !body || !body.simulated || body.bodyType != RigidbodyType2D.Dynamic)
                return false;
            traversal.LaunchUpwards(speed);
            GamePresentation.PresentationEvents.Report(GamePresentation.PlayEvent.Bounced, this, source);
            return true;
        }

        private void RecordRunAnimation()
        {
            if (enteredRunAnimation || !CanRun || !animator || !animator.isActiveAndEnabled || !animator.isInitialized)
                return;

            // A jump can replace the animation while the same charge is still active.
            enteredRunAnimation = animator.GetCurrentAnimatorStateInfo(0).fullPathHash == RunState ||
                                  (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).fullPathHash == RunState);
        }

        private void ResetRunup()
        {
            enteredRunAnimation = false;
            hadFlatRunupSupport = false;
            runDropPeak = null;
            walkedDistance = 0f;
            runSpeedBlend = 0f;
        }

        private void StopWalking(bool preserveVerticalVelocity = false)
        {
            SetOpeningFallAnimation(false);
            SetFallingAnimation(false);
            reaction = Reaction.None;
            reactionRemaining = 0f;
            bounceElapsed = 0f;
            ResetRunup();
            runForPresentation = false;
            lanceThrust = null;
            traversal?.Cancel(preserveVerticalVelocity);
            body.linearVelocityX = 0f;
            if (animator && animator.isActiveAndEnabled && animator.isInitialized && animator.runtimeAnimatorController)
            {
                if (hasRespawnParameter) animator.ResetTrigger(RespawnParameter);
                if (hasWallStopParameter) animator.ResetTrigger(WallStopParameter);
            }
            SetWalkingAnimation(false);
            SetActing(false);
        }

        private void SetActing(bool acting)
        {
            if (IsActing == acting) return;
            IsActing = acting;
            ActionChanged?.Invoke(acting);
        }

        private void SetWalkingAnimation(bool moving)
        {
            if (!animator || !animator.isActiveAndEnabled || !animator.isInitialized) return;
            if (hasMovingParameter)
            {
                if (animator.GetBool(MovingParameter) != moving)
                    animator.SetBool(MovingParameter, moving);
            }
            if (hasRunningParameter)
            {
                bool running = moving && CanRun;
                if (animator.GetBool(RunningParameter) != running)
                    animator.SetBool(RunningParameter, running);
            }
            if (hasJumpingParameter)
            {
                bool jumping = reaction == Reaction.None && IsJumping;
                if (animator.GetBool(JumpingParameter) != jumping)
                    animator.SetBool(JumpingParameter, jumping);
            }
        }

        private void SetFallingAnimation(bool falling)
        {
            if (!hasFallingParameter || !animator || !animator.isActiveAndEnabled || !animator.isInitialized)
                return;
            if (animator.GetBool(FallingParameter) != falling)
                animator.SetBool(FallingParameter, falling);
        }

        internal void HitWall(int direction, WallStopReason reason, Collider2D obstacle = null)
        {
            if (reaction != Reaction.None || IsInConversation) return;
            // 冲锋撞上薄板/裂墙，但助跑距离不足以进入奔跑冲击：记录失败原因供演出教学使用。
            var marker = obstacle ? obstacle.GetComponentInParent<IBreakable>() : null;
            var breakable = marker as Component;
            bool failedCharge = (marker is BreakableBlock || marker is MillObstacle) &&
                                breakEnabled && !CanUseRunImpact && !IsJumping;
            StopWalking();
            LastWallStopReason = reason;
            bounceDirection = -direction;
            bounceStartX = body.position.x;
            body.linearVelocityY = Mathf.Min(0f, body.linearVelocityY);
            reaction = Reaction.WallStop;
            reactionRemaining = Mathf.Max(wallBounceSeconds + Time.fixedDeltaTime, AnimationSeconds("WallStop", 1f));
            SetActing(true);
            TriggerAnimation(WallStopParameter, hasWallStopParameter);
            ShowDialogue(Time.unscaledTimeAsDouble);
            onWallStopped?.Invoke(reason);
            GamePresentation.PresentationEvents.Report(GamePresentation.PlayEvent.WallBlocked, this, value: direction);
            if (failedCharge)
                GamePresentation.PresentationEvents.Report(GamePresentation.PlayEvent.BreakChargeFailed, this, breakable);
        }

        private void AdvanceReaction(float deltaTime)
        {
            body.linearVelocityX = 0f;
            if (reaction == Reaction.WallStop && bounceElapsed < wallBounceSeconds)
            {
                bounceElapsed = Mathf.Min(wallBounceSeconds, bounceElapsed + deltaTime);
                float current = bounceElapsed / wallBounceSeconds;
                float targetX = bounceStartX + bounceDirection * wallBounceDistance * (2f * current - current * current);
                float distance = Mathf.Max(0f, (targetX - body.position.x) * bounceDirection);
                distance = traversal.LimitRetreat(bounceDirection, distance);
                body.linearVelocityX = bounceDirection * distance / deltaTime;
            }
            reactionRemaining -= deltaTime;
            if (reactionRemaining <= 0f) StopWalking();
        }

        private bool TriggerAnimation(int parameter, bool exists)
        {
            if (!exists || !animator || !animator.isActiveAndEnabled || !animator.runtimeAnimatorController) return false;
            animator.ResetTrigger(parameter);
            animator.SetTrigger(parameter);
            return true;
        }

        private float AnimationSeconds(string name, float fallback)
        {
            if (animator && animator.runtimeAnimatorController)
                foreach (var clip in animator.runtimeAnimatorController.animationClips)
                    if (clip.name == name) return Mathf.Max(0.02f, clip.length / Mathf.Max(0.01f, animator.speed));
            return fallback;
        }

        private void ShowDialogue(double now)
        {
            // Mainline speech owns both artwork and text. Legacy artwork has no text and must never
            // become visible when a bark is rejected by a cooldown, a story or its priority.
            var presentation = GamePresentation.PresentationRuntime.Instance;
            if (presentation && presentation.Scene && presentation.Scene.player == this)
            {
                HideDialogue();
                return;
            }
            if (!dialogueBox) return;
            if (!GamePresentation.PresentationRuntime.Instance) GameEventCenter.RequestSfx(GameplaySfx.SpeechBubblePop);
            if (speechBubble) speechBubble.Show();
            else dialogueBox.SetActive(true);
            dialogueDeadline = now + dialogueSeconds;
        }

        private void HideDialogue()
        {
            if (speechBubble) speechBubble.Hide();
            else if (dialogueBox && dialogueBox.activeSelf) dialogueBox.SetActive(false);
            dialogueDeadline = double.PositiveInfinity;
        }
    }
}
