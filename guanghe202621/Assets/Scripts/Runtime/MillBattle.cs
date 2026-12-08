using System.Collections.Generic;
using UnityEngine;
using GamePresentation;
using GameSaving;

namespace LevelKit
{
    [DefaultExecutionOrder(400)]
    public sealed class MillBattle : MonoBehaviour, ISaveGameParticipant
    {
        public MillSurface center, roof;
        MillPrincessRide ride;
        PlayerActionController player;
        CapsuleCollider2D actor;
        Rigidbody2D wheel;
        BlockManipulation controls;
        Collider2D[] blades;
        readonly HashSet<Collider2D> roofLandingIgnoredBlades = new();
        const float RoofLandingHeightTolerance = .06f;
        const float RoofLandingWidthFraction = .65f;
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
        float exteriorRightMargin = 2f;
        [SerializeField, Min(.05f), Tooltip("竖直上移时长。")]
        float exteriorRiseSeconds = 1.2f;
        [SerializeField, Min(.05f), Tooltip("终点右移时长。")]
        float exteriorNudgeSeconds = .45f;
        SpriteRenderer princess;
        Renderer princessVoice;
        static MillBattle current;
        Vector2 Hub => wheel.position;
        readonly List<Collider2D> shapes = new List<Collider2D>();
        readonly HashSet<Rigidbody2D> carried = new HashSet<Rigidbody2D>();
        readonly ContactPoint2D[] contacts = new ContactPoint2D[16];
        CameraPerformanceManager storyCamera;
        CameraPerformanceManager exteriorCamera;
        readonly List<(Renderer renderer, bool wasOff)> exteriorPrincessRenderers = new();
        internal static bool PlayingIntroduction => current && current.storyCamera;
        internal static bool PlayingExteriorShot => current && current.exteriorCamera;
        bool showingAscent;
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
            public bool approach, entryBark, departed, ascentQueued, platformAnnounced, centerAnnounced, reachedCenter;
            public float angle;
            public string rideState;
        }
        Progress state = new Progress();
        public string SaveKey => "mill.battle";
        public string CaptureSaveState()
        {
            state.angle = wheel.rotation;
            state.rideState = ride.CaptureRideState();
            return JsonUtility.ToJson(state);
        }
        public void RestoreSaveState(string json)
        {
            RestoreRoofLandingBladeCollisions();
            EndShot(true);
            state = JsonUtility.FromJson<Progress>(json) ?? new Progress();
            wheel.rotation = state.angle;
            if (!ride.RestoreRideState(state.rideState))
            {
                // 兼容旧存档：旧 active 就表示公主已经在屋顶。
                if (state.active) ride.ResumeBattle();
                else if (state.intro) ride.RestoreAwaitingDialogue();
            }
            ride.Finished = state.won;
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
            foreach (var blade in blades) Ignore(blade, ground, true);
            nextHint = Time.time + 5f; nextTaunt = Time.time + 12f;
        }
        void OnDestroy()
        {
            if (player) player.ReturnedToCheckpoint -= OnCheckpointReturn;
            if (smokeSprite) Destroy(smokeSprite);
            if (smokeTexture) Destroy(smokeTexture);
            if (current == this) current = null;
        }
        public static bool ManagedBlock(Rigidbody2D b) =>
            current && current.carried.Contains(b);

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
        void Update()
        {
            AdvanceSmoke();
            var ui = PresentationRuntime.Instance;
            if (!ui || !ui.CanPresent || state.won) return;
            DetectApproach(ui);
            if (ride.AwaitingDialogue && !state.intro)
            {
                state.intro=true;
                player.StopForPresentation();
                float third = ride.Third.Position.y;
                HoldShot(ui, new Vector2(Hub.x, (Hub.y + third) * .5f),
                    Mathf.Max(8.4f, (Hub.y - third) * .5f + 2f), .45f);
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
                    HoldShot(ui, Hub + Vector2.up, 8f, .35f);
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
                HoldShot(ui, Hub + Vector2.up, 8f, .35f);
                showingAscent=true;
            }
            if (showingAscent && !ui.Director.Active && !ui.Director.HasPendingEpisodes)
            {
                player.RefreshCameraRegion();
                EndShot(false);
            }
            if (ui.Director.Active || ui.Director.HasPendingEpisodes) return;
            if (!player.StandingOn(summit))
            {
                DetectPursuitBarks(ui);
                return;
            }
            state.won=ride.Finished=true;
            wheel.angularVelocity=0;
            player.StopForPresentation();
            if (captureClip && FindAnyObjectByType<AudioManager>() is AudioManager audio) audio.PlaySfx(captureClip);
            else GameEventCenter.RequestSfx(GameplaySfx.PhysicsBlockAttach);
            BeginSmoke();
            ui.Director.Enqueue("mill.rescue");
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

        void OnDrawGizmosSelected()
        {
            if (!approachDoor) return;
            Rect zone = ApproachZone(approachDoor.bounds);
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireCube(new Vector3(zone.center.x, zone.center.y, approachDoor.transform.position.z), zone.size);
        }

        void HoldShot(PresentationRuntime ui, Vector2 focus, float size, float seconds)
        {
            if (!ui.cameraPerformance || !ui.Scene.levelCamera) return;
            if (!storyCamera) ui.cameraAnchor.Capture(ui.Scene.levelCamera, player.transform);
            storyCamera = ui.cameraPerformance;
            storyCamera.HoldShot(this, focus, size, seconds);
        }

        /// <summary>剧情命令在台词所在节点触发，不等待整个 arrival 播完。</summary>
        public static bool TryPlayCommand(string command)
        {
            if (!current || !current.ride) return false;
            if (command == "mill.blade_enter") { current.ride.EnterBlade(); return true; }
            if (command != "mill.princess_depart") return false;
            current.ride.CompleteDialogue();
            current.state.departed = current.ride.HasDeparted;
            var ui = PresentationRuntime.Instance;
            if (ui && current.state.departed) current.HoldShot(ui, current.Hub + Vector2.up, 10.6f, .8f);
            return true;
        }

        /// <summary>从已有转子、三楼检查点构造镜头，无需修改场景上的绑定。</summary>
        public static bool TryPlayStoryCamera(string keys, float hold)
        {
            var ui = PresentationRuntime.Instance;
            if (!current || !ui || !ui.cameraPerformance || string.IsNullOrWhiteSpace(keys)) return false;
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
                    bool nudge = targetX > startX + .01f;
                    shots.Add(new CameraPerformanceManager.Shot
                    {
                        position = new Vector2(startX, focusY), orthographicSize = current.exteriorSize,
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
                Vector2 position;
                float size;
                switch (key)
                {
                    case "mill_attic": position = new Vector2(current.Hub.x, third + 12.95f); size = 5.8f; break;
                    case "mill_blade_left": position = new Vector2(current.Hub.x - 10.125f, third + 12.95f); size = 6.2f; break;
                    case "mill_launch_platform": position = new Vector2(current.Hub.x - 10.125f, third + 3.5f); size = 6.2f; break;
                    default: return false;
                }
                shots.Add(new CameraPerformanceManager.Shot { position = position, orthographicSize = size,
                    moveDuration = .8f, holdDuration = Mathf.Max(.35f, hold) });
            }
            current.EndShot(true);
            current.player.RefreshCameraRegion();
            ui.cameraAnchor.Capture(ui.Scene.levelCamera, current.player.transform);
            ui.cameraPerformance.PlaySequence(shots);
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

        void UpdateRoofLanding()
        {
            if (!ride.PrincessReachedRoof || !summit || !summit.enabled || !actor.enabled || player.IsRespawning)
            {
                RestoreRoofLandingBladeCollisions();
                return;
            }

            var platform = summit.bounds;
            var playerBounds = actor.bounds;
            float distanceFromCenter = Mathf.Abs(playerBounds.center.x - platform.center.x);
            if (distanceFromCenter > platform.extents.x * RoofLandingWidthFraction ||
                playerBounds.min.y < platform.max.y - RoofLandingHeightTolerance)
            {
                RestoreRoofLandingBladeCollisions();
                return;
            }

            if (!state.won && !player.StandingOn(summit))
            {
                foreach (var blade in blades)
                    if (blade && blade.enabled && !Physics2D.GetIgnoreCollision(actor, blade))
                    {
                        Physics2D.IgnoreCollision(actor, blade, true);
                        roofLandingIgnoredBlades.Add(blade);
                    }
                return;
            }

            // Let a blade clear the capsule before restoring contacts on the ridge.
            foreach (var blade in roofLandingIgnoredBlades)
                if (blade && blade.enabled && actor.Distance(blade).isOverlapped) return;
            RestoreRoofLandingBladeCollisions();
        }

        void RestoreRoofLandingBladeCollisions()
        {
            foreach (var blade in roofLandingIgnoredBlades) Ignore(actor, blade, false);
            roofLandingIgnoredBlades.Clear();
        }

        void OnCheckpointReturn(Vector2 position)
        {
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
            if (smokePuffs == null || !smokePuffs[0].gameObject.activeSelf || GameStateManager.Current != GameState.Playing) return;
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
            if (GameStateManager.Current!=GameState.Playing || state.won) return;
            if (!state.active || player.IsRespawning) return;
            // Preserve normal attachments to the rotating wheel. No combat timer,
            // generated obstacles, forced detach or scripted knockback.
            foreach (var block in ManipulableBlock.ActiveBlocks)
            {
                if (!block || !block.Body.simulated || block.Body.bodyType != RigidbodyType2D.Dynamic) continue;
                var body = block.Body;
                bool attached = controls.Linked(body, wheel, true);
                if (attached) carried.Add(body);
                else if (!carried.Remove(body)) continue;
                body.GetAttachedColliders(shapes);
                foreach (var shape in shapes)
                {
                    if (shape.isTrigger) continue;
                    Ignore(shape, ground, attached);
                    Ignore(shape, floor, attached);
                    Ignore(shape, summit, attached);
                    foreach (var blade in blades) Ignore(shape, blade, attached);
                }
            }
        }

        void EndShot(bool immediate)
        {
            showingAscent = false;
            if (storyCamera) storyCamera.ReleaseShot(this, immediate);
            storyCamera = null;
        }

        void OnDisable()
        {
            RestoreRoofLandingBladeCollisions();
            RestoreExteriorPrincess(false);
            EndShot(true);
            ClearSmoke();
        }
    }
}
