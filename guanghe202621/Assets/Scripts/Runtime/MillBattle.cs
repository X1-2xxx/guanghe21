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
        public MillObstacle[] sites;
        [Min(1)] public float growthInterval = 18;
        MillPrincessRide ride;
        PlayerActionController player;
        CapsuleCollider2D actor;
        Rigidbody2D wheel;
        BlockManipulation controls;
        Collider2D[] blades;
        Collider2D floor, summit;
        public Collider2D ground;
        SpriteRenderer princess;
        static MillBattle current;
        Vector2 Hub => wheel.position;
        readonly List<Collider2D> shapes = new List<Collider2D>();
        readonly Dictionary<Rigidbody2D,float> swept = new Dictionary<Rigidbody2D,float>();
        readonly HashSet<Rigidbody2D> carried = new HashSet<Rigidbody2D>();
        readonly ContactPoint2D[] contacts = new ContactPoint2D[16];
        CameraPerformanceManager storyCamera;
        internal static bool PlayingIntroduction => current && current.storyCamera;
        bool showingAscent;
        [System.Serializable] sealed class Progress
        {
            // Keep the serialized names. active records the princess landing, centerReached starts combat.
            public bool intro, active, centerReached, won;
            public float grow, angle;
            public int growths;
        }
        Progress state = new Progress();
        public string SaveKey => "mill.battle";
        public string CaptureSaveState()
        {
            state.angle = wheel.rotation;
            return JsonUtility.ToJson(state);
        }
        public void RestoreSaveState(string json)
        {
            EndShot(true);
            state = JsonUtility.FromJson<Progress>(json);
            wheel.rotation = state.angle;
            if (state.active) ride.ResumeBattle();

            ride.Finished = state.won;
        }

        void Awake()
        {
            current = this;
            ride = GetComponent<MillPrincessRide>();
            wheel = ride.Wheel;
            player = FindAnyObjectByType<PlayerActionController>();
            controls = FindAnyObjectByType<BlockManipulation>();
            actor = player.GetComponent<CapsuleCollider2D>();

            princess = ride.Princess.GetComponentInChildren<SpriteRenderer>();
            floor = center.GetComponent<Collider2D>();
            summit = roof.GetComponent<Collider2D>();
            blades = System.Array.ConvertAll(ride.Blades, b => b.GetComponent<Collider2D>());
            foreach (var blade in blades) Ignore(blade, ground, true);
        }
        void OnDestroy()
        {
            if (current == this) current = null;
        }
        public static bool ManagedBlock(Rigidbody2D b) =>
            current && current.state.centerReached && current.carried.Contains(b);

        bool StandingOnDeck()
        {
            int n = actor.GetContacts(contacts);
            for (int i=0;i<n;i++)
            {
                var hit=contacts[i];
                if ((hit.collider==floor || hit.otherCollider==floor) &&
                    hit.point.y >= floor.bounds.max.y-.06f && actor.bounds.center.y > hit.point.y &&
                    Mathf.Abs(hit.normal.y)>.5f) return true;
            }
            return false;
        }
        bool Near(Vector2 p) => Mathf.Abs(p.x-Hub.x)<22 && p.y>ride.Third.Position.y-.6f && p.y<Hub.y+24;
        static void Ignore(Collider2D a,Collider2D b,bool ignore)
        {
            if (a && b && a.enabled && b.enabled && Physics2D.GetIgnoreCollision(a,b)!=ignore)
                Physics2D.IgnoreCollision(a,b,ignore);
        }
        void Update()
        {
            var ui = PresentationRuntime.Instance;
            if (!ui || !ui.CanPresent || state.won) return;

            if (ride.AwaitingDialogue && !state.intro)
            {
                state.intro=true;
                player.StopForPresentation();
                storyCamera = ui.cameraPerformance;
                ui.cameraAnchor.Capture(ui.Scene.levelCamera, player.transform);
                float third = ride.Third.Position.y;
                storyCamera.HoldShot(this, new Vector2(Hub.x, (Hub.y + third) * .5f),
                    Mathf.Max(8.4f, (Hub.y - third) * .5f + 2f), .45f);
                ui.Director.Enqueue("mill.arrival");
            }
            if (ride.AwaitingDialogue && state.intro && !ui.Director.Active && !ui.Director.HasPendingEpisodes)
            {
                ride.CompleteDialogue();
                var shot = ui.Scene.FindCameraTarget("mill_princess_ride");
                if (!ride.AwaitingDialogue && storyCamera && shot?.value != null)
                    storyCamera.HoldShot(this, shot.value.position, shot.orthographicSize, .8f);
            }
            if (!ride.PrincessReachedRoof) return;
            if (!state.active)
            {
                state.active=true;
                ui.Director.Enqueue("mill.ascent");
                if (storyCamera) storyCamera.HoldShot(this, Hub + Vector2.up, 8f, .35f);
                showingAscent=true;
            }
            if (showingAscent && !ui.Director.Active && !ui.Director.HasPendingEpisodes)
            {
                player.RefreshCameraRegion();
                EndShot(false);
            }
            if (!state.centerReached) return;
            if (!new Rect((Vector2)actor.bounds.min,(Vector2)actor.bounds.size).Overlaps(new Rect((Vector2)princess.bounds.min,(Vector2)princess.bounds.size))) return;
            state.won=ride.Finished=true;
            wheel.angularVelocity=0;
            player.StopForPresentation();
            ui.Director.Enqueue("mill.rescue");
        }

        void FixedUpdate()
        {
            if (GameStateManager.Current!=GameState.Playing || state.won) return;
            if (!state.active || player.IsRespawning) return;
            if (!state.centerReached)
            {
                if (!StandingOnDeck()) return;
                state.centerReached=true;
                state.grow=growthInterval;
            }
            foreach(var block in ManipulableBlock.ActiveBlocks)
            {
                if (!block || !block.Body.simulated || block.Body.bodyType!=RigidbodyType2D.Dynamic) continue;
                var b=block.Body;
                bool attached=controls.Linked(b,wheel,true);
                if (attached) carried.Add(b);
                else if (carried.Remove(b))
                {
                    // Restore contacts even if tape was removed outside the arena.
                    b.GetAttachedColliders(shapes);
                    foreach (var c in shapes)
                    {
                        Ignore(c,ground,false);
                        Ignore(c,floor,false);
                        Ignore(c,summit,false);
                        foreach (var blade in blades) Ignore(c,blade,false);
                    }
                }
                if (!Near(b.position) && !attached) continue;
                HandleBlock(b,attached);
            }
            state.grow-=Time.fixedDeltaTime;
            if (state.grow<=0) Grow();
        }

        void HandleBlock(Rigidbody2D b,bool attached)
        {
            b.GetAttachedColliders(shapes);
            bool hit=false;
            foreach(var c in shapes)
            {
                if (c.isTrigger) continue;
                Ignore(c,ground,attached);
                Ignore(c,floor,attached);
                Ignore(c,summit,attached);
                foreach(var blade in blades)
                {
                    // Query the actual rotating polygon even when the effector allows passage.
                    Ignore(c,blade,attached);
                    if (!attached && c.Distance(blade).distance<=.025f) hit=true;
                }
            }
            if (!hit || swept.TryGetValue(b,out float until) && Time.time<until) return;
            swept[b]=Time.time+.65f;
            controls.RemoveBlockConnections(b);
            var tangent=Vector2.Perpendicular(Hub-b.worldCenterOfMass).normalized;
            b.linearVelocity=tangent*3.5f+Vector2.down*4.5f;
            b.angularVelocity=90;
        }

        void Grow()
        {
            int count=0;
            foreach(var s in sites) if(s.gameObject.activeSelf) count++;
            if(count<2)
                for(int i=0;i<sites.Length;i++)
                {
                    var s=sites[(state.growths+i)%sites.Length];
                    if(s.gameObject.activeSelf || !s.Clear()) continue;
                    s.gameObject.SetActive(true);
                    state.growths+=i+1;
                    break;
                }
            state.grow=growthInterval;
        }

        void EndShot(bool immediate)
        {
            showingAscent = false;
            if (storyCamera) storyCamera.ReleaseShot(this, immediate);
            storyCamera = null;
        }

        void OnDisable() => EndShot(true);
    }
}
