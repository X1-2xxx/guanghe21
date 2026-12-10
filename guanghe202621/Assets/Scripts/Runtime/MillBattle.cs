using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;
using GamePresentation;
using GameSaving;

namespace LevelKit
{
    [DefaultExecutionOrder(400)]
    public sealed class MillBattle : MonoBehaviour, ISaveGameParticipant
    {
        public MillSurface center, roof;
        [SerializeField, Min(0f), InspectorName("轮毂安全区半径")] float safeZoneRadius;
        [SerializeField, Min(1f), InspectorName("阁楼玩法镜头正交尺寸")] float atticCameraSize = 7.5f;
        [SerializeField, InspectorName("阁楼玩法镜头高度偏移")] float atticCameraLift = 2.5f;
        [SerializeField, InspectorName("阁楼镜头区域")] CameraRegion atticView;
        [SerializeField, Min(.1f), InspectorName("物块归位线距中央平台的高度差")] float atticBlockDepth = 4.7f;
        const float PrincessDialogueSize = 7f;
        const float PrincessRideSize = 6.55f;
        const float StoryReturnExtraSeconds = .6f;
        MillPrincessRide ride;
        PlayerActionController player;
        CapsuleCollider2D actor;
        Rigidbody2D wheel;
        BlockManipulation controls;
        Collider2D[] blades;
        PhysicsMaterial2D bladeMaterial;
        readonly HashSet<Collider2D> playerIgnoredBlades = new();
        PolygonCollider2D ridingBlade;
        Vector2[] bladePath;
        float bladeLocalX, bladeSlideSpeed;
        bool ridingUpperEdge;
        Collider2D slideOffBlade;
        float bladeReleaseUntil;
        const float BladeReleaseSeconds = .2f;
        const float RoofLandingHeightTolerance = .06f;
        const float RoofLandingWidthFraction = .65f;
        const float RoofApproachSpeed = 2.6f;
        const float RoofApproachTimeout = 1.8f;
        bool roofApproachLocked;
        float roofApproachRemaining, roofTargetBodyX;
        Collider2D floor, summit;
        public Collider2D ground;
        [SerializeField, InspectorName("临近城堡剧情对应的门")] SpriteRenderer approachDoor;
        [SerializeField, Tooltip("抓回公主时的咔哒声；留空沿用物块连接音效。")] AudioClip captureClip;
        [SerializeField, Tooltip("抓回公主时的白烟；留空使用内置轻量白烟。")] ParticleSystem captureSmoke;
        [Header("磨坊外景镜头（磨坊之前）")]
        [SerializeField, Min(0f), Tooltip("终点缩放；0 = 沿用当前玩法缩放。")]
        float exteriorSize = 0f;
        [SerializeField, Tooltip("终点机位相对风车转轴的高度偏移。")]
        float exteriorFocusYOffset = 3f;
        [SerializeField, Min(0f), Tooltip("风车与画面右缘的留白；风车会出画时才右移，调大则右移更多、风车更居中。")]
        float exteriorRightMargin = 1.8f;
        [SerializeField, Min(.05f), Tooltip("竖直上移时长。")]
        float exteriorRiseSeconds = 1.8f;
        [SerializeField, Min(.05f), Tooltip("终点右移时长。")]
        float exteriorNudgeSeconds = .7f;
        SpriteRenderer princess;
        Renderer princessVoice;
        static MillBattle current;
        Vector2 Hub => wheel.position;
        readonly List<Collider2D> shapes = new List<Collider2D>();
        readonly HashSet<Rigidbody2D> carried = new HashSet<Rigidbody2D>();
        readonly HashSet<Rigidbody2D> blocksInSafeZone = new HashSet<Rigidbody2D>();
        readonly List<Rigidbody2D> atticBlocks = new List<Rigidbody2D>();
        readonly ContactPoint2D[] contacts = new ContactPoint2D[16];
        CameraPerformanceManager storyCamera;
        CameraPerformanceManager exteriorCamera;
        readonly List<(Renderer renderer, bool wasOff)> exteriorPrincessRenderers = new();
        internal static bool PlayingIntroduction => current && current.storyCamera;
        internal static bool PlayingExteriorShot => current && current.exteriorCamera;
        bool showingAscent;
        bool holdingLaunchPlatform;
        Campfire entrance;
        bool wasOnBlade, pendingBlade, hadLaunchAttempt, pendingFall;
        float nextHint, nextTaunt, smokeElapsed;
        SpriteRenderer[] smokePuffs;
        Sprite smokeSprite;
        Texture2D smokeTexture;
        [System.Serializable] sealed class Progress
        {
            // Preserve the existing save key and story progress for earlier saves.
            public bool intro, active, won;
            public bool roofApproachPending;
            public bool approach, entryBark, departed, ascentQueued, platformAnnounced, centerAnnounced, reachedCenter, atticViewReached, atticBlocksReleased;
            public float angle;
            public string rideState;
        }
        Progress state = new Progress();
        public string SaveKey => "mill.battle";
        internal static bool OwnsBladeCollider(Collider2D collider) => current && current.blades != null &&
            System.Array.IndexOf(current.blades, collider) >= 0;
        public string CaptureSaveState()
        {
            state.angle = wheel.rotation;
            state.rideState = ride.CaptureRideState();
            return JsonUtility.ToJson(state);
        }
        public void RestoreSaveState(string json)
        {
            StopRoofApproach();
            EndBladeRide();
            RestoreSlideOffBladeCollision();
            RestoreRoofLandingBladeCollisions();
            // The story is restored first and may already be holding the platform shot for a saved line.
            if (!holdingLaunchPlatform) EndShot(true);
            state = JsonUtility.FromJson<Progress>(json) ?? new Progress();
            wheel.rotation = state.angle;
            if (!ride.RestoreRideState(state.rideState))
            {
                // 兼容旧存档：旧 active 就表示公主已经在屋顶。
                if (state.active) ride.ResumeBattle();
                else if (state.intro) ride.RestoreAwaitingDialogue();
            }
            if (state.won) BeginFinale();
            roofApproachRemaining = RoofApproachTimeout;
            if (state.atticBlocksReleased) SetAtticBlocksSimulated(true);
            else UpdateAtticBlockSimulation();
            wasOnBlade = pendingBlade = hadLaunchAttempt = pendingFall = false;
            nextHint = Time.time + 4f; nextTaunt = Time.time + 10f;
            ClearSmoke();
        }

        void Awake()
        {
            current = this;
            ride = GetComponent<MillPrincessRide>();
            wheel = ride.Wheel;
            player = FindAnyObjectByType<PlayerActionController>();
            controls = FindAnyObjectByType<BlockManipulation>();
            actor = player.GetComponent<CapsuleCollider2D>();
            player.ReturnedToCheckpoint += OnCheckpointReturn;

            princess = ride.Princess.GetComponentInChildren<SpriteRenderer>();
            var performance = ride.Princess.GetComponentInChildren<PrincessPerformance>();
            princessVoice = performance ? performance.GetComponent<Renderer>() : princess;
            floor = center.GetComponent<Collider2D>();
            summit = roof.GetComponent<Collider2D>();
            blades = System.Array.ConvertAll(ride.Blades, b => b.GetComponent<Collider2D>());
            RemoveDecorativeAtticCollision();
            bladeMaterial = new PhysicsMaterial2D("Windmill Blade") { friction = .02f };
            foreach (var blade in blades)
            {
                if (blade) blade.sharedMaterial = bladeMaterial;
                Ignore(blade, ground, true);
            }
            nextHint = Time.time + 5f; nextTaunt = Time.time + 12f;
        }

        void Start()
        {
            ConfigureAtticBlocks();
            if (state.atticBlocksReleased) SetAtticBlocksSimulated(true);
            else UpdateAtticBlockSimulation();
        }

        void ConfigureAtticBlocks()
        {
            var deck = floor.bounds;
            float reach = 0f;
            foreach (var blade in blades)
            {
                if (!blade) continue;
                var bounds = blade.bounds;
                var corner = new Vector2(Mathf.Abs(bounds.center.x - Hub.x) + bounds.extents.x,
                    Mathf.Abs(bounds.center.y - Hub.y) + bounds.extents.y);
                reach = Mathf.Max(reach, corner.magnitude);
            }
            reach += 1.5f; // Allow room for the block itself to overlap the blade tip.
            var room = Rect.MinMaxRect(Hub.x - reach, deck.max.y - atticBlockDepth, Hub.x + reach, Hub.y + reach);
            foreach (var block in center.transform.parent.GetComponentsInChildren<ManipulableBlock>())
            {
                Vector2 start = block.InitialPosition;
                if (start.x < deck.min.x - .5f || start.x > deck.max.x + .5f ||
                    start.y < deck.max.y - .5f || start.y > deck.max.y + 2.5f) continue;
                block.Boundary.enabled = true;
                block.Boundary.SetWindmillRoom(room);
                if (block.Body.bodyType == RigidbodyType2D.Dynamic) atticBlocks.Add(block.Body);
            }
        }

        void UpdateAtticBlockSimulation()
        {
            if (state.atticBlocksReleased || atticBlocks.Count == 0) return;

            // Older saves may have reached the upstairs sequence without the door flag.
            state.atticBlocksReleased = state.approach || state.intro || state.active;
            SetAtticBlocksSimulated(state.atticBlocksReleased);
        }

        void SetAtticBlocksSimulated(bool simulated)
        {
            foreach (var body in atticBlocks)
                if (body && body.simulated != simulated) body.simulated = simulated;
        }

#if UNITY_EDITOR
        void OnDrawGizmosSelected()
        {
            var color = Gizmos.color;
            if (approachDoor)
            {
                Rect zone = ApproachZone(approachDoor.bounds);
                Gizmos.color = Color.yellow;
                Gizmos.DrawWireCube(new Vector3(zone.center.x, zone.center.y, approachDoor.transform.position.z), zone.size);
            }
            if (safeZoneRadius > 0f && TryGetComponent<MillPrincessRide>(out var millRide) && millRide.Wheel)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawWireSphere(millRide.Wheel.transform.position, safeZoneRadius);
            }
            Gizmos.color = color;
        }
#endif
        void RemoveDecorativeAtticCollision()
        {
            if (ground is not TilemapCollider2D collider || !ground.TryGetComponent<Tilemap>(out var tiles)) return;
            // Main's decorative crossbeam and upper walls use the shared Ground tilemap.
            for (int x = 155; x <= 166; x++)
                tiles.SetColliderType(new Vector3Int(x, 50, 0), Tile.ColliderType.None);
            for (int y = 46; y <= 51; y++)
            {
                tiles.SetColliderType(new Vector3Int(155, y, 0), Tile.ColliderType.None);
                tiles.SetColliderType(new Vector3Int(166, y, 0), Tile.ColliderType.None);
            }
            collider.ProcessTilemapChanges();
        }

        void OnDestroy()
        {
            if (player) player.ReturnedToCheckpoint -= OnCheckpointReturn;
            if (bladeMaterial) Destroy(bladeMaterial);
            if (smokeSprite) Destroy(smokeSprite);
            if (smokeTexture) Destroy(smokeTexture);
            if (current == this) current = null;
        }
        public static bool ManagedBlock(Rigidbody2D b) =>
            current && current.isActiveAndEnabled && current.gameObject.scene == b.gameObject.scene &&
            current.controls && current.controls.Linked(b, current.wheel, true);

        internal static bool TryGetAtticView(PlayerActionController actor, Vector2 feet, out Vector2 focus,
            out float size, out bool roofCloseup)
        {
            focus = default;
            size = 0f;
            roofCloseup = false;
            var mill = current;
            if (!mill || !mill.isActiveAndEnabled || mill.player != actor || !mill.state.active) return false;
            var roofBounds = mill.summit.bounds;
            if (mill.state.won && feet.y >= roofBounds.max.y - .25f && feet.y <= roofBounds.max.y + 1.5f &&
                feet.x >= roofBounds.min.x - .6f && feet.x <= roofBounds.max.x + .6f)
            {
                roofCloseup = true;
                focus = new Vector2(roofBounds.center.x, roofBounds.max.y + 1.25f);
                return true;
            }
            if (actor.StandingOn(mill.floor)) mill.state.atticViewReached = true;
            var region = mill.atticView;
            Vector2 regionFocus = region && region.Center ? (Vector2)region.Center.position :
                new Vector2(mill.Hub.x, mill.floor.bounds.max.y + mill.atticCameraLift);
            float regionSize = region && region.OrthographicSize > 0f ? region.OrthographicSize : mill.atticCameraSize;
            if (!mill.state.atticViewReached || feet.y < regionFocus.y - regionSize ||
                Mathf.Abs(feet.x - mill.Hub.x) > 13f) return false;
            focus = regionFocus;
            size = regionSize;
            return true;
        }

        internal static bool AwaitingLanding(Campfire fire) =>
            current && current.ride && current.ride.WaitingForLanding && current.ride.Third == fire;

        internal static Campfire FirstLanding(PlayerActionController actor, Vector2 feet)
        {
            var mill = current;
            if (!mill || mill.player != actor || !mill.ride.WaitingForLanding) return null;
            var fire = mill.ride.Third;
            // Both disconnected halves of the third floor share the Ground tilemap.
            if (!fire || Mathf.Abs(feet.y - fire.Position.y) > .06f ||
                Mathf.Abs(feet.x - mill.Hub.x) > 8.5f || !actor.StandingOn(mill.ground)) return null;
            mill.ride.Arrive();
            return fire;
        }

        static void Ignore(Collider2D a,Collider2D b,bool ignore)
        {
            if (a && b && a.enabled && b.enabled && Physics2D.GetIgnoreCollision(a,b)!=ignore)
                Physics2D.IgnoreCollision(a,b,ignore);
        }

        bool InSafeZone(Vector2 position) =>
            safeZoneRadius > 0f && (position - Hub).sqrMagnitude <= safeZoneRadius * safeZoneRadius;

        internal static bool BladeTapeHidden(Collider2D target, Vector2 point) =>
            current && current.isActiveAndEnabled && target.attachedRigidbody == current.wheel &&
            target.TryGetComponent<MillSurface>(out var surface) && surface.blade && current.InSafeZone(point);
        void Update()
        {
            AdvanceSmoke();
            var ui = PresentationRuntime.Instance;
            if (!ui || !ui.CanPresent) return;
            if (state.won)
            {
                UpdateRoofApproach(ui);
                return;
            }
            DetectApproach(ui);
            if (ride.AwaitingDialogue && !state.intro)
            {
                state.intro=true;
                player.StopForPresentation();
                float frameTop = ride.Princess.position.y + 2.15f;
                HoldShot(ui, new Vector2(Hub.x, frameTop - PrincessDialogueSize), PrincessDialogueSize, .6f);
                ui.Director.Enqueue("mill.arrival");
            }
            // 旧存档可能从没有 departure command 的旧版剧情末尾恢复。
            if (ride.AwaitingDialogue && state.intro && ui.Director.HasCompleted("mill.arrival") &&
                !ui.Director.Active && !ui.Director.HasPendingEpisodes)
            {
                ride.CompleteDialogue();
                state.departed = ride.HasDeparted;
            }
            if (!ride.PrincessReachedRoof)
            {
                if (state.departed && ui.Director.HasCompleted("mill.arrival") && !storyCamera)
                {
                    player.StopForPresentation();
                    HoldShot(ui, Hub + Vector2.up, PrincessDialogueSize, .55f);
                }
                return;
            }
            state.active = true;
            if (!state.ascentQueued && ui.Director.HasCompleted("mill.arrival") && !ui.Director.Active && !ui.Director.HasPendingEpisodes)
            {
                // scheduled/completed 属于剧情存档；避免旧版 active 存档再次播教学。
                state.ascentQueued = true;
                if (ui.Director.HasScheduled("mill.ascent")) { EndShot(false); return; }
                ui.Director.Enqueue("mill.ascent");
                showingAscent=true;
            }
            if (showingAscent && !ui.Director.Active && !ui.Director.HasPendingEpisodes)
            {
                player.RefreshCameraRegion(minimumSeconds: 1.15f);
                EndShot(false);
            }
            if (ui.Director.Active || ui.Director.HasPendingEpisodes) return;
            if (!TryBeginRoofFinale()) DetectPursuitBarks(ui);
        }

        bool TryBeginRoofFinale()
        {
            if (state.won || !state.active || !ride.PrincessReachedRoof || player.IsRespawning ||
                player.IsInConversation || !actor.enabled || !summit || !summit.enabled) return false;
            var feet = actor.bounds;
            var roofBounds = summit.bounds;
            if (feet.center.x < roofBounds.min.x || feet.center.x > roofBounds.max.x ||
                Mathf.Abs(feet.min.y - roofBounds.max.y) > RoofLandingHeightTolerance ||
                !player.StandingOn(summit)) return false;
            var ui = PresentationRuntime.Instance;
            if (!ui || !ui.CanPresent || ui.Director.Active || ui.Director.HasPendingEpisodes) return false;

            state.won = true;
            state.roofApproachPending = true;
            roofApproachRemaining = RoofApproachTimeout;
            BeginFinale();
            player.StopForPresentation();
            player.RefreshCameraRegion();
            UpdateRoofApproach(ui);
            return true;
        }

        float RoofTargetX()
        {
            var bounds = summit.bounds;
            float x = actor.bounds.center.x;
            float princessX = ride.Roof.position.x;
            // Leave space to face her, and keep the entire walking route supported.
            float padding = Mathf.Min(actor.bounds.extents.x + .1f, bounds.extents.x * .5f);
            float target = Mathf.MoveTowards(x, princessX, Mathf.Max(0f, Mathf.Abs(princessX - x) - .95f));
            return Mathf.Clamp(target, bounds.min.x + padding, bounds.max.x - padding);
        }

        void UpdateRoofApproach(PresentationRuntime ui)
        {
            if (!state.roofApproachPending || ui.Director.Active || ui.Director.HasPendingEpisodes) return;
            var body = actor.attachedRigidbody;
            if (!roofApproachLocked)
            {
                roofApproachLocked = player.BeginConversation();
                if (!roofApproachLocked) return;
                roofTargetBodyX = body.position.x + RoofTargetX() - actor.bounds.center.x;
            }
            if (!ride.FinaleParked ||
                (roofApproachRemaining > 0f && Mathf.Abs(body.position.x - roofTargetBodyX) > .035f)) return;

            state.roofApproachPending = false;
            int facing = ride.Roof.position.x < actor.bounds.center.x ? -1 : 1;
            StopRoofApproach();
            player.SetOpeningWalking(facing, false);
            if (captureClip && FindAnyObjectByType<AudioManager>() is AudioManager audio) audio.PlaySfx(captureClip);
            else GameEventCenter.RequestSfx(GameplaySfx.PhysicsBlockAttach);
            BeginSmoke();
            ui.Director.Enqueue("mill.rescue");
        }

        void MoveRoofApproach()
        {
            if (!state.roofApproachPending || !roofApproachLocked || roofApproachRemaining <= 0f) return;
            roofApproachRemaining -= Time.fixedDeltaTime;
            var body = actor.attachedRigidbody;
            var position = body.position;
            float nextX = Mathf.MoveTowards(position.x, roofTargetBodyX, RoofApproachSpeed * Time.fixedDeltaTime);
            if (Mathf.Abs(nextX - position.x) > .001f)
            {
                player.SetOpeningWalking(nextX < position.x ? -1 : 1, true);
                body.MovePosition(new Vector2(nextX, position.y));
            }
            else if (player.IsActing) player.StopForPresentation();
        }

        void StopRoofApproach()
        {
            if (!roofApproachLocked) return;
            roofApproachLocked = false;
            if (!player) return;
            player.StopForPresentation();
            player.EndConversation();
        }

        void BeginFinale()
        {
            EndBladeRide();
            RestoreSlideOffBladeCollision();
            RestoreRoofLandingBladeCollisions();
            // The spinning scenery must no longer carry or push any taped objects.
            if (controls) controls.RemoveBlockConnections(wheel);
            foreach (var body in carried)
            {
                if (!body) continue;
                body.GetAttachedColliders(shapes);
                foreach (var shape in shapes)
                {
                    if (shape.isTrigger) continue;
                    Ignore(shape, ground, false);
                    Ignore(shape, floor, false);
                    Ignore(shape, summit, false);
                }
            }
            carried.Clear();
            blocksInSafeZone.Clear();
            var clearView = actor.bounds;
            clearView.Encapsulate(new Bounds(clearView.center + Vector3.right * (RoofTargetX() - clearView.center.x), clearView.size));
            if (princessVoice) clearView.Encapsulate(princessVoice.bounds);
            clearView.Expand(.22f);
            ride.BeginFinale(clearView);
        }

        Campfire FindEntrance()
        {
            if (!entrance)
            {
                float nearest = float.PositiveInfinity;
                foreach (var fire in Campfire.InScene)
                {
                    if (!fire || fire.gameObject.scene != gameObject.scene || fire.Position.y > ride.Third.Position.y - 10f) continue;
                    float distance = Vector2.Distance(fire.Position, new Vector2(Hub.x - 8f, ride.Third.Position.y - 17f));
                    if (distance < nearest && Mathf.Abs(fire.Position.x - Hub.x) < 20f) { nearest = distance; entrance = fire; }
                }
            }
            return entrance;
        }

        void DetectApproach(PresentationRuntime ui)
        {
            if (!state.approach && !player.IsRespawning && ReachedApproach())
            {
                state.approach = true;
                UpdateAtticBlockSimulation();
                if (approachDoor) player.StopForPresentation();
                ui.Director.Enqueue("mill.approach");
            }
            if (!state.entryBark && state.approach && ui.Director.HasCompleted("mill.approach") &&
                !ui.Director.Active && !ui.Director.HasPendingEpisodes &&
                actor.bounds.center.x > Hub.x - 7f && actor.bounds.center.x < Hub.x + 10f &&
                actor.bounds.min.y < ride.Third.Position.y - 8f && ui.PlayBark("mill.entry", player))
                state.entryBark = true;
        }

        bool ReachedApproach()
        {
            if (!approachDoor)
            {
                var fire = FindEntrance();
                return fire && fire.IsCurrent;
            }
            var bounds = actor.bounds;
            return ApproachZone(approachDoor.bounds).Contains(new Vector2(bounds.center.x, bounds.min.y));
        }

        static Rect ApproachZone(Bounds door) =>
            Rect.MinMaxRect(door.min.x - .55f, door.min.y - .45f, door.min.x + .23f, door.min.y + 1.25f);


        void HoldShot(PresentationRuntime ui, Vector2 focus, float size, float seconds,
            float extraReturnSeconds = 0f, float returnOrthographicSize = 0f)
        {
            if (!ui.cameraPerformance || !ui.Scene.levelCamera) return;
            if (!storyCamera) ui.cameraAnchor.Capture(ui.Scene.levelCamera, player.transform);
            storyCamera = ui.cameraPerformance;
            storyCamera.HoldShot(this, focus, size, seconds, extraReturnSeconds, returnOrthographicSize);
        }

        /// <summary>剧情命令在台词所在节点触发，不等待整个 arrival 播完。</summary>
        public static bool TryPlayCommand(string command)
        {
            if (!current || !current.ride) return false;
            if (command == "mill.blade_enter") { current.ride.EnterBlade(); return true; }
            if (command != "mill.princess_depart") return false;
            current.ride.CompleteDialogue();
            current.state.departed = current.ride.HasDeparted;
            return true;
        }

        /// <summary>从已有转子、三楼检查点构造镜头，无需修改场景上的绑定。</summary>
        public static bool TryPlayStoryCamera(string keys, float hold)
        {
            var ui = PresentationRuntime.Instance;
            if (!current || !ui || !ui.cameraPerformance || string.IsNullOrWhiteSpace(keys)) return false;
            if (keys == "mill_launch_platform")
            {
                if (!current.holdingLaunchPlatform || !ui.cameraPerformance.IsPerforming)
                {
                    var focus = new Vector2(current.Hub.x - 10.125f, current.ride.Third.Position.y + .6f);
                    current.HoldShot(ui, focus, PrincessDialogueSize, 1.35f,
                        extraReturnSeconds: 1f, returnOrthographicSize: current.player.CurrentCameraRegionSize);
                    current.holdingLaunchPlatform = true;
                }
                return true;
            }
            if (keys == "mill_launch_return")
            {
                current.EndShot(false);
                return true;
            }
            if (keys == "mill_princess_ride")
            {
                TryPlayCommand("mill.princess_depart");
                if (!current.state.departed) return true;
                // Replacing the held dialogue shot starts from the current pose.
                current.storyCamera = null;
                var princessRide = current.ride;
                ui.cameraPerformance.PlaySequence(new[] { new CameraPerformanceManager.Shot
                {
                    target = princessRide.Princess,
                    offset = new Vector2(0f, -1.1f),
                    orthographicSize = PrincessRideSize,
                    moveDuration = .5f,
                    holdDuration = .15f,
                    canLeave = () => !princessRide || princessRide.PrincessReachedRoof
                } }, extraReturnSeconds: StoryReturnExtraSeconds, returnOrthographicSize: PrincessDialogueSize);
                return true;
            }
            var shots = new List<CameraPerformanceManager.Shot>();
            float third = current.ride.Third.Position.y;
            bool exterior = false;
            foreach (string entryKey in keys.Split(','))
            {
                string key = entryKey.Trim();
                if (key == "mill_exterior")
                {
                    exterior = true;
                    // Use the final zoom to frame the windmill near the right side of the shot.
                    Camera view = ui.Scene.levelCamera;
                    float halfHeight = current.exteriorSize > 0f ? current.exteriorSize : view.orthographicSize;
                    float halfWidth = halfHeight * (view ? Mathf.Max(.1f, view.aspect) : 16f / 9f);
                    float startX = current.player.TryGetPresentationCameraPosition(out Vector3 here)
                        ? here.x : (view ? view.transform.position.x : current.Hub.x);
                    float focusY = current.Hub.y + current.exteriorFocusYOffset;
                    float margin = Mathf.Clamp(current.exteriorRightMargin, 0f, Mathf.Max(0f, halfWidth - .5f));
                    float targetX = current.Hub.x - (halfWidth - margin);
                    float riseX = Mathf.Min(startX, targetX);
                    bool nudge = targetX > riseX + .01f;
                    shots.Add(new CameraPerformanceManager.Shot
                    {
                        position = new Vector2(riseX, focusY), orthographicSize = current.exteriorSize,
                        moveDuration = current.exteriorRiseSeconds,
                        // 还要右移时不停留，直接接下一段；不需要右移时才由这一段承担停留。
                        holdDuration = nudge ? 0f : Mathf.Max(.35f, hold)
                    });
                    if (nudge)
                        shots.Add(new CameraPerformanceManager.Shot
                        {
                            position = new Vector2(targetX, focusY), orthographicSize = current.exteriorSize,
                            moveDuration = current.exteriorNudgeSeconds, holdDuration = Mathf.Max(.35f, hold)
                        });
                    continue;
                }
                if (key != "mill_attic") return false;
                shots.Add(new CameraPerformanceManager.Shot
                {
                    position = new Vector2(ui.Scene.levelCamera.transform.position.x, third + 12.95f),
                    orthographicSize = 6.8f,
                    moveDuration = .8f,
                    holdDuration = Mathf.Max(.35f, hold)
                });
            }
            if (exterior)
            {
                current.EndShot(true);
                current.player.RefreshCameraRegion();
                ui.cameraAnchor.Capture(ui.Scene.levelCamera, current.player.transform);
            }
            else current.storyCamera = null;
            ui.cameraPerformance.PlaySequence(shots, extraReturnSeconds: exterior ? .2f : StoryReturnExtraSeconds,
                returnOrthographicSize: exterior ? 0f : PrincessDialogueSize);
            if (exterior && ui.cameraPerformance.IsPerforming) current.HidePrincessForExterior(ui.cameraPerformance);
            return true;
        }

        void HidePrincessForExterior(CameraPerformanceManager camera)
        {
            RestoreExteriorPrincess(false);
            exteriorCamera = camera;
            exteriorCamera.PerformanceEnded += RestoreExteriorPrincess;
            foreach (var renderer in ride.Princess.GetComponentsInChildren<Renderer>(true))
            {
                exteriorPrincessRenderers.Add((renderer, renderer.forceRenderingOff));
                renderer.forceRenderingOff = true;
            }
        }

        void RestoreExteriorPrincess(bool completed)
        {
            if (exteriorCamera) exteriorCamera.PerformanceEnded -= RestoreExteriorPrincess;
            exteriorCamera = null;
            foreach (var entry in exteriorPrincessRenderers)
                if (entry.renderer) entry.renderer.forceRenderingOff = entry.wasOff;
            exteriorPrincessRenderers.Clear();
        }

        void DetectPursuitBarks(PresentationRuntime ui)
        {
            if (player.IsRespawning) return;
            float third = ride.Third.Position.y;
            Vector2 feet = new Vector2(actor.bounds.center.x, actor.bounds.min.y);
            bool outsidePlatform = feet.x > Hub.x - 16f && feet.x < Hub.x - 4f && Mathf.Abs(feet.y - third) < 2f;
            if (feet.y > third + 3f) hadLaunchAttempt = true;
            else if (hadLaunchAttempt && feet.y < third + .5f)
            { pendingFall = true; hadLaunchAttempt = false; }
            bool onBlade = StandingOnBlade();
            if (onBlade && !wasOnBlade) pendingBlade = true;
            wasOnBlade = onBlade;
            bool onCenter = player.StandingOn(floor);
            state.reachedCenter |= onCenter || state.centerAnnounced;
            if (!ui.HeadVisible)
            {
                if (pendingFall && ui.PlayBark("mill.fall", player)) pendingFall = false;
                else if (!state.centerAnnounced && onCenter && ui.PlayBark("mill.center", player)) state.centerAnnounced = true;
                else if (pendingBlade && ui.PlayBark("mill.blade", player)) pendingBlade = false;
                else if (outsidePlatform && !state.platformAnnounced && ui.PlayBark("mill.platform", player)) state.platformAnnounced = true;
                else if (outsidePlatform)
                {
                    bool airStopShown = player.HasFootSupport && ui.TryPlayAirStopHint("mill.air_stop");
                    if (!airStopShown && Time.time >= nextHint && ui.PlayBark("mill.stack_hint", player, guidance: true))
                        nextHint = Time.time + 16f;
                }
                else if (state.reachedCenter && Time.time >= nextTaunt &&
                    BubbleDialogView.IsSpeakerInView(princessVoice, ui.Scene.levelCamera))
                {
                    if (ui.PlayBark("mill.princess_taunt", princessVoice))
                    { nextTaunt = Time.time + 13f; }
                }
            }
        }

        bool StandingOnBlade()
        {
            if (ridingBlade) return true;
            int count = actor.GetContacts(contacts);
            for (int i = 0; i < count; i++)
            {
                var hit = contacts[i];
                foreach (var blade in blades)
                    if ((hit.collider == blade || hit.otherCollider == blade) && hit.point.y <= actor.bounds.center.y && Mathf.Abs(hit.normal.y) > .35f) return true;
            }
            return false;
        }

        internal static void UpdateRoofLanding(PlayerActionController actor)
        {
            if (current && current.isActiveAndEnabled && current.player == actor) current.UpdateRoofLanding();
        }

        internal static bool HasBladeSupport(PlayerActionController actor) =>
            current && current.isActiveAndEnabled && current.player == actor && current.ridingBlade;

        void UpdateRoofLanding()
        {
            if (state.won || TryBeginRoofFinale()) return;
            if (ridingBlade && (player.IsActing || !player.CanRideWindmill)) EndBladeRide();
            if (slideOffBlade && Time.fixedTime >= bladeReleaseUntil &&
                (!slideOffBlade.enabled || !actor.enabled || !actor.Distance(slideOffBlade).isOverlapped))
                RestoreSlideOffBladeCollision();

            if (!ride.PrincessReachedRoof || !summit || !summit.enabled || !actor.enabled || player.IsRespawning)
            {
                RestoreRoofLandingBladeCollisions();
                return;
            }

            var playerBounds = actor.bounds;
            var feet = new Vector2(playerBounds.center.x, playerBounds.min.y);
            if (BladeShouldYield(feet))
            {
                EndBladeRide();
                foreach (var blade in blades)
                {
                    if (!blade || !blade.enabled) continue;
                    Ignore(actor, blade, true);
                    playerIgnoredBlades.Add(blade);
                }
                return;
            }

            // Let a blade clear the capsule before restoring contacts.
            foreach (var blade in playerIgnoredBlades)
                if (blade && blade.enabled && actor.Distance(blade).isOverlapped) return;
            RestoreRoofLandingBladeCollisions();
        }

        bool BladeShouldYield(Vector2 feet)
        {
            var deck = floor.bounds;
            bool atCenterPlatform = floor.enabled &&
                feet.x + actor.bounds.extents.x > deck.min.x && feet.x - actor.bounds.extents.x < deck.max.x &&
                feet.y >= deck.max.y - .06f && feet.y <= deck.max.y + .15f;
            var platform = summit.bounds;
            bool approachingRoof = summit.enabled &&
                Mathf.Abs(feet.x - platform.center.x) <= platform.extents.x * RoofLandingWidthFraction &&
                feet.y >= platform.max.y - RoofLandingHeightTolerance;
            bool nearRoofEdge = summit.enabled && feet.x >= platform.min.x && feet.x <= platform.max.x &&
                feet.y >= platform.max.y - RoofLandingHeightTolerance && feet.y <= platform.max.y + .3f;
            return atCenterPlatform || InSafeZone(feet) || ((approachingRoof || nearRoofEdge) && !player.StandingOn(summit));
        }

        void RestoreRoofLandingBladeCollisions()
        {
            foreach (var blade in playerIgnoredBlades)
                if (blade != slideOffBlade && blade != ridingBlade) Ignore(actor, blade, false);
            playerIgnoredBlades.Clear();
        }

        void RestoreSlideOffBladeCollision()
        {
            if (slideOffBlade && !playerIgnoredBlades.Contains(slideOffBlade)) Ignore(actor, slideOffBlade, false);
            slideOffBlade = null;
        }

        void OnCheckpointReturn(Vector2 position)
        {
            EndBladeRide();
            RestoreSlideOffBladeCollision();
            RestoreRoofLandingBladeCollisions();
            if (state.active && !state.won && hadLaunchAttempt) pendingFall = true;
            hadLaunchAttempt = false; wasOnBlade = pendingBlade = false;
        }

        void BeginSmoke()
        {
            if (captureSmoke) { captureSmoke.Play(true); return; }
            if (!smokeSprite)
            {
                const int size = 32;
                smokeTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Mill Capture Smoke", hideFlags = HideFlags.DontSave };
                var pixels = new Color[size * size];
                for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
                {
                    float radius = Vector2.Distance(new Vector2(x + .5f, y + .5f), Vector2.one * (size * .5f)) / (size * .5f);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01((1f - radius) * 5f));
                }
                smokeTexture.SetPixels(pixels); smokeTexture.Apply(false, true);
                smokeSprite = Sprite.Create(smokeTexture, new Rect(0, 0, size, size), Vector2.one * .5f, size);
                smokeSprite.hideFlags = HideFlags.DontSave;
            }
            if (smokePuffs == null)
            {
                smokePuffs = new SpriteRenderer[7];
                for (int i = 0; i < smokePuffs.Length; i++)
                {
                    var puff = new GameObject("Capture Smoke " + i, typeof(SpriteRenderer));
                    puff.transform.SetParent(transform, true);
                    smokePuffs[i] = puff.GetComponent<SpriteRenderer>();
                    smokePuffs[i].sprite = smokeSprite;
                    smokePuffs[i].sortingLayerID = princess.sortingLayerID;
                    smokePuffs[i].sortingOrder = princess.sortingOrder + 20;
                }
            }
            smokeElapsed = 0f;
            foreach (var puff in smokePuffs) puff.gameObject.SetActive(true);
        }

        void AdvanceSmoke()
        {
            if (smokePuffs == null || smokePuffs.Length == 0 || !smokePuffs[0].gameObject.activeSelf ||
                GameStateManager.Current != GameState.Playing) return;
            smokeElapsed += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(smokeElapsed / 1.2f);
            for (int i = 0; i < smokePuffs.Length; i++)
            {
                float angle = i * Mathf.PI * 2f / smokePuffs.Length;
                var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                smokePuffs[i].transform.position = (Vector3)(Hub + Vector2.up * .5f + direction * (.35f + progress * 1.15f) + Vector2.up * progress * .9f);
                smokePuffs[i].transform.localScale = Vector3.one * Mathf.Lerp(.6f, 1.6f, progress);
                smokePuffs[i].color = new Color(1f, .98f, .92f, .65f * (1f - progress));
            }
            if (progress >= 1f) ClearSmoke();
        }

        void ClearSmoke()
        {
            if (captureSmoke) captureSmoke.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (smokePuffs == null) return;
            foreach (var puff in smokePuffs) if (puff) puff.gameObject.SetActive(false);
        }

        void FixedUpdate()
        {
            UpdateAtticBlockSimulation();
            if (GameStateManager.Current != GameState.Playing) return;
            if (state.won)
            {
                EndBladeRide();
                MoveRoofApproach();
                return;
            }
            // The attic props need protection from the first physics step, including before the roof sequence.
            foreach (var block in ManipulableBlock.ActiveBlocks)
            {
                if (!block || !block.Body.simulated || block.Body.bodyType != RigidbodyType2D.Dynamic) continue;
                var body = block.Body;
                bool wasAttached = carried.Contains(body);
                bool attached = (state.active || wasAttached) && controls.Linked(body, wheel, true);
                bool safe = InSafeZone(body.worldCenterOfMass);
                bool wasSafe = blocksInSafeZone.Contains(body);
                if (attached) carried.Add(body);
                else carried.Remove(body);
                if (safe) blocksInSafeZone.Add(body);
                else blocksInSafeZone.Remove(body);
                if (!attached && !wasAttached && !safe && !wasSafe) continue;
                body.GetAttachedColliders(shapes);
                foreach (var shape in shapes)
                {
                    if (shape.isTrigger) continue;
                    Ignore(shape, ground, attached);
                    Ignore(shape, floor, attached);
                    Ignore(shape, summit, attached);
                    foreach (var blade in blades) Ignore(shape, blade, attached || safe);
                }
            }
            if (state.active && !player.IsRespawning) FollowBladeSupport();
            else EndBladeRide();
        }

        void FollowBladeSupport()
        {
            int count = actor.GetContacts(contacts);
            ContactPoint2D support = default;
            Collider2D surface = null;
            var bounds = actor.bounds;
            for (int i = 0; i < count; i++)
            {
                var hit = contacts[i];
                if (!hit.enabled || hit.normal.y <= .35f || hit.point.y >= bounds.center.y) continue;
                var other = hit.collider == actor ? hit.otherCollider : hit.collider;
                if (!other || Physics2D.GetIgnoreCollision(actor, other)) continue;
                // Let fixed floors take over immediately when stepping off the wheel.
                if (other.attachedRigidbody != wheel && ridingBlade) EndBladeRide();
                if (other == floor || other == summit || other == ground) return;
                if (other.attachedRigidbody != wheel && !carried.Contains(other.attachedRigidbody)) continue;
                if (surface && support.normal.y >= hit.normal.y) continue;
                surface = other;
                support = hit;
            }
            if (ridingBlade)
            {
                AdvanceBladeRide();
                return;
            }
            if (!surface) return;

            var supportBody = surface.attachedRigidbody;
            bool bareBlade = supportBody == wheel;
            Vector2 velocity = bareBlade
                ? ride.BladePointVelocity(new Vector2(bounds.center.x, bounds.min.y))
                : supportBody.GetPointVelocity(support.point);
            if (bareBlade && surface is PolygonCollider2D blade && !player.IsActing && player.CanRideWindmill &&
                Vector2.Dot(actor.attachedRigidbody.linearVelocity - velocity, support.normal) < 1f)
            {
                ridingBlade = blade;
                bladePath = blade.GetPath(0);
                bladeLocalX = blade.transform.InverseTransformPoint(support.point).x - blade.offset.x;
                ridingUpperEdge = Vector2.Dot(blade.transform.up, support.normal) > 0f;
                bladeSlideSpeed = 0f;
                Ignore(actor, ridingBlade, true);
                AdvanceBladeRide();
                return;
            }
            player.FollowWindmillSupport(supportBody, velocity, support.normal);
        }

        void AdvanceBladeRide()
        {
            if (!ridingBlade.enabled || !player.CanRideWindmill ||
                !SampleBladeEdge(bladeLocalX, out var edge, out var tangent))
            {
                EndBladeRide();
                return;
            }
            float dt = Time.fixedDeltaTime;
            var body = actor.attachedRigidbody;
            bladeSlideSpeed += Vector2.Dot(Physics2D.gravity * body.gravityScale, tangent) * dt;
            var nextLocalX = bladeLocalX +
                ridingBlade.transform.InverseTransformVector(tangent * (bladeSlideSpeed * dt)).x;
            if (!SampleBladeEdge(nextLocalX, out var nextSurfacePoint, out var nextSurfaceTangent))
            {
                EndBladeRide(tangent * bladeSlideSpeed, falling: true);
                return;
            }

            var nextEdge = nextSurfacePoint + ride.BladePointVelocity(nextSurfacePoint) * dt;
            var tangentPoint = nextSurfacePoint + nextSurfaceTangent;
            var nextTangent = tangentPoint + ride.BladePointVelocity(tangentPoint) * dt - nextEdge;
            nextTangent.Normalize();
            var normal = new Vector2(-nextTangent.y, nextTangent.x) * (ridingUpperEdge ? 1f : -1f);
            if (normal.y <= .15f || BladeShouldYield(nextEdge))
            {
                EndBladeRide(nextTangent * bladeSlideSpeed, falling: true);
                return;
            }

            // The contact follows the blade in local space, while the capsule stays upright.
            var bounds = actor.bounds;
            var radius = bounds.extents.x;
            var center = nextEdge + normal * (radius + .008f) + Vector2.up * (bounds.extents.y - radius);
            body.MovePosition(center + (body.position - (Vector2)bounds.center));
            bladeLocalX = nextLocalX;
        }

        bool SampleBladeEdge(float localX, out Vector2 point, out Vector2 tangent)
        {
            point = default;
            tangent = default;
            float best = ridingUpperEdge ? float.NegativeInfinity : float.PositiveInfinity;
            var frame = ridingBlade.transform;
            for (int i = 0; i < bladePath.Length; i++)
            {
                Vector2 a = bladePath[i], b = bladePath[(i + 1) % bladePath.Length];
                if (localX < Mathf.Min(a.x, b.x) || localX > Mathf.Max(a.x, b.x) || Mathf.Approximately(a.x, b.x))
                    continue;
                float y = Mathf.Lerp(a.y, b.y, (localX - a.x) / (b.x - a.x));
                if (ridingUpperEdge ? y <= best : y >= best) continue;
                best = y;
                point = frame.TransformPoint(new Vector2(localX, y) + ridingBlade.offset);
                tangent = ((Vector2)frame.TransformVector(b.x > a.x ? b - a : a - b)).normalized;
            }
            return tangent != Vector2.zero;
        }

        void EndBladeRide(Vector2 velocity = default, bool falling = false)
        {
            if (!ridingBlade) return;
            var blade = ridingBlade;
            ridingBlade = null;
            bladePath = null;
            if (falling)
            {
                RestoreSlideOffBladeCollision();
                slideOffBlade = blade;
                bladeReleaseUntil = Time.fixedTime + BladeReleaseSeconds;
                player.LeaveWindmillBlade(velocity);
            }
            else if (!playerIgnoredBlades.Contains(blade))
            {
                Ignore(actor, blade, false);
            }
        }

        void EndShot(bool immediate)
        {
            showingAscent = false;
            holdingLaunchPlatform = false;
            if (storyCamera) storyCamera.ReleaseShot(this, immediate);
            storyCamera = null;
        }

        void OnDisable()
        {
            StopRoofApproach();
            EndBladeRide();
            RestoreSlideOffBladeCollision();
            RestoreRoofLandingBladeCollisions();
            RestoreExteriorPrincess(false);
            EndShot(true);
            ClearSmoke();
        }
    }
}
