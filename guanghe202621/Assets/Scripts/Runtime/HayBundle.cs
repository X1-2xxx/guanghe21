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
        [Tooltip("接近多少距离时让堂吉诃德感叹干草捆（0 用默认 3）")]
        [SerializeField, Min(0f)] private float observeDistance = 3f;

        private const float ObservationInterval = .25f;

        private Rigidbody2D body;
        private bool split;
        private float nextObservationAt;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private bool observationLogged;
#endif

        private void Awake() => body = GetComponent<Rigidbody2D>();

        private void Update()
        {
            if (split || !isActiveAndEnabled || Time.time < nextObservationAt) return;
            nextObservationAt = Time.time + ObservationInterval;
            var ui = GamePresentation.PresentationRuntime.Instance;
            if (!ui || !ui.CanPresent || !ui.Scene || !ui.Scene.player) return;
            // 让出正在展示的气泡与剧情，下一拍再试：避免被更高优先级挡掉后浪费掉“只播一次”的机会。
            if (ui.Director.Active || ui.HeadVisible) return;
            var actor = ui.Scene.player.GetComponent<CapsuleCollider2D>();
            if (!actor) return;
            float gap = NearestGap(actor);
            if (gap > (observeDistance > 0f ? observeDistance : 3f)) return;
            ReportObservation(ui.Scene.player, gap);
        }

        // 复合碰撞体上贴到草捆也算“看见捆好的干草”，兜底距离判断。
        private void OnCollisionEnter2D(Collision2D collision) => TryObserveContact(collision);
        private void OnCollisionStay2D(Collision2D collision) => TryObserveContact(collision);

        private void TryObserveContact(Collision2D collision)
        {
            if (split || !isActiveAndEnabled || Time.time < nextObservationAt) return;
            var otherBody = collision.rigidbody;
            var player = otherBody ? otherBody.GetComponent<PlayerActionController>() : null;
            if (!player && collision.collider) player = collision.collider.GetComponentInParent<PlayerActionController>();
            if (!player) return;
            var ui = GamePresentation.PresentationRuntime.Instance;
            if (!ui || !ui.CanPresent || !ui.Scene || ui.Scene.player != player) return;
            if (ui.Director.Active || ui.HeadVisible) return;
            nextObservationAt = Time.time + ObservationInterval;
            ReportObservation(player, 0f);
        }

        private float NearestGap(CapsuleCollider2D actor)
        {
            // 草捆根节点没有 Collider2D，碰撞体挂在三块子物上：对子碰撞体求最近距离，缺数据时退回根节点距离。
            float gap = Vector2.Distance(actor.bounds.center, transform.position);
            if (bundlePieces == null) return gap;
            foreach (var piece in bundlePieces)
            {
                if (!piece || !piece.enabled) continue;
                var distance = actor.Distance(piece);
                if (distance.isValid) gap = Mathf.Min(gap, distance.distance);
            }
            return gap;
        }

        private void ReportObservation(Component player, float gap)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!observationLogged)
            {
                observationLogged = true;
                Debug.Log($"HayBundle {name}: 上报 HayStackSeen（最近距离 {gap:0.##}）", this);
            }
#endif
            GamePresentation.PresentationEvents.Report(GamePresentation.PlayEvent.HayStackSeen, player, this);
        }

        public bool TryBreak(PlayerActionController attacker, Vector2 hitPoint, Vector2 direction)
        {
            if (split || !isActiveAndEnabled || !hayBlockPrefab || !attacker ||
                bundlePieces == null || bundlePieces.Length != 3 || !attacker.BreakEnabled ||
                Mathf.Abs(direction.x) < .5f) return false;

            split = true;
            if (manipulation) manipulation.RemoveBlockConnections(body);
            Vector2 origin = body.position;
            Quaternion pose = Quaternion.Euler(0f, 0f, body.rotation);
            body.simulated = false;

            for (int i = 0; i < bundlePieces.Length; i++)
            {
                var marker = bundlePieces[i];
                Vector3 localCenter = transform.InverseTransformPoint(marker.transform.TransformPoint(marker.offset));
                var position = new Vector3(origin.x, origin.y, transform.position.z) + pose * localCenter;
                var piece = Instantiate(hayBlockPrefab, position, pose, transform.parent);
                piece.name = "散落干草 " + (i + 1);
            }

            GameEventCenter.RequestSfx(GameplaySfx.ThinBoardBreak);
            if (rope) StartCoroutine(BlinkRope());
            else gameObject.SetActive(false);
            return true;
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
