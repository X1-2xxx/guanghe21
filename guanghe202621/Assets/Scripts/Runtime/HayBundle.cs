using System.Collections;
using UnityEngine;

namespace LevelKit
{
    [DisallowMultipleComponent, RequireComponent(typeof(ManipulableBlock))]
    public sealed class HayBundle : MonoBehaviour, IBreakable
    {
        [SerializeField] private GameObject hayBlockPrefab;
        [SerializeField] private BlockManipulation manipulation;
        [SerializeField] private BoxCollider2D[] bundlePieces;
        [SerializeField] private SpriteRenderer rope;
        [SerializeField, Min(.02f)] private float blinkInterval = .08f;
        [SerializeField, Min(.1f), Tooltip("主角靠近仍捆着的草块时显示提示，不需要先撞到草捆。")]
        private float observationDistance = 2.5f;

        private const float ObservationInterval = .25f;

        private Rigidbody2D body;
        private bool split;
        private float nextObservationAt;
        private bool observationReported;

        private readonly GameObject[] loosePieces = new GameObject[3];
        private SpriteRenderer[] boundArt;
        private bool[] boundVisibility;

        private void Awake()
        {
            body = GetComponent<Rigidbody2D>();
            boundArt = GetComponentsInChildren<SpriteRenderer>(true);
            boundVisibility = System.Array.ConvertAll(boundArt, visual => visual.enabled);
        }

        internal bool IsSplit => split;
        internal int LoosePieceCount => loosePieces.Length;
        internal GameObject GetLoosePiece(int index) => loosePieces[index];

        internal void RestoreBundle()
        {
            if (!body || (!split && gameObject.activeSelf)) return;
            StopAllCoroutines();
            foreach (var loose in loosePieces)
                if (loose) { loose.SetActive(false); Destroy(loose); }
            System.Array.Clear(loosePieces, 0, loosePieces.Length);
            for (int i = 0; i < boundArt.Length; i++)
                if (boundArt[i]) boundArt[i].enabled = boundVisibility[i];
            split = false;
            body.simulated = true;
            gameObject.SetActive(true);
        }

        private void Update()
        {
            if (split || observationReported || !body || !body.simulated || Time.time < nextObservationAt) return;
            nextObservationAt = Time.time + ObservationInterval;
            var ui = GamePresentation.PresentationRuntime.Instance;
            if (!ui || !ui.CanPresent || ui.Director.Active || ui.Director.HasPendingEpisodes || ui.HeadVisible) return;
            var player = ui.Scene.player;
            if (player.gameObject.scene != gameObject.scene || player.IsRespawning || player.IsInConversation) return;
            var capsule = player.GetComponent<CapsuleCollider2D>();
            var camera = ui.Scene.levelCamera;
            if (!capsule || !camera || bundlePieces == null) return;
            foreach (var piece in bundlePieces)
            {
                if (!piece || !piece.enabled || !piece.gameObject.activeInHierarchy) continue;
                var distance = capsule.Distance(piece);
                if (!distance.isValid || distance.distance > observationDistance) continue;
                Vector3 visible = camera.WorldToViewportPoint(piece.bounds.ClosestPoint(capsule.bounds.center));
                if (visible.z <= 0f || visible.x < 0f || visible.x > 1f || visible.y < 0f || visible.y > 1f) continue;
                observationReported = true;
                GamePresentation.PresentationEvents.Report(GamePresentation.PlayEvent.HayStackSeen, player, this);
                return;
            }
        }

        public bool TryBreak(PlayerActionController attacker, Vector2 hitPoint, Vector2 direction)
        {
            if (split || !isActiveAndEnabled || !hayBlockPrefab || !attacker ||
                bundlePieces == null || bundlePieces.Length != 3 || !attacker.BreakEnabled ||
                Mathf.Abs(direction.x) < .5f) return false;

            split = true;
            if (manipulation) manipulation.RemoveBlockConnections(body);
            body.simulated = false;
            CreateLoosePieces(new Vector3(body.position.x, body.position.y, transform.position.z),
                Quaternion.Euler(0f, 0f, body.rotation));

            GameEventCenter.RequestSfx(GameplaySfx.ThinBoardBreak);
            if (rope) StartCoroutine(BlinkRope());
            else gameObject.SetActive(false);
            return true;
        }

        internal void RestoreSplit(Vector3 position, Quaternion rotation)
        {
            if (!body || !hayBlockPrefab || bundlePieces == null || bundlePieces.Length != loosePieces.Length) return;
            if (!split) CreateLoosePieces(position, rotation);
            split = true;
            body.simulated = false;
            StopAllCoroutines();
            gameObject.SetActive(false);
        }

        private void CreateLoosePieces(Vector3 origin, Quaternion pose)
        {
            var bundle = GetComponent<ManipulableBlock>();
            var originalRotation = Quaternion.Euler(0f, 0f, bundle.InitialRotation);
            for (int i = 0; i < bundlePieces.Length; i++)
            {
                var marker = bundlePieces[i];
                Vector3 localCenter = transform.InverseTransformPoint(marker.transform.TransformPoint(marker.offset));
                var position = origin + pose * localCenter;
                var piece = Instantiate(hayBlockPrefab, position, pose, transform.parent);
                loosePieces[i] = piece;
                piece.name = "散落干草 " + (i + 1);
                var block = piece.GetComponent<ManipulableBlock>();
                Vector2 floorSpawn = bundle.InitialPosition + (Vector2)(originalRotation * localCenter);
                block.Boundary.BindToOriginalFloor(bundle.InitialPosition, floorSpawn, bundle.Boundary.VerticalPadding);
                block.RestoreSpawnPose(position, pose.eulerAngles.z);
            }
        }

        private IEnumerator BlinkRope()
        {
            // The loose blocks already exist. Only the binding remains visible at the impact pose.
            foreach (var piece in bundlePieces)
                foreach (var visual in piece.GetComponentsInChildren<SpriteRenderer>())
                    if (visual != rope) visual.enabled = false;

            var wait = new WaitForSeconds(blinkInterval);
            for (int step = 0; step < 5; step++)
            {
                rope.enabled = step % 2 == 0;
                yield return wait;
            }
            rope.enabled = false;
            gameObject.SetActive(false);
        }
    }
}
