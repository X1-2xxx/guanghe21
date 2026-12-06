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

        private const float ContactInterval = .25f;

        private Rigidbody2D body;
        private bool split;
        private float nextContactAt;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private bool observationLogged;
#endif

        private void Awake() => body = GetComponent<Rigidbody2D>();

        // 只有真正撞到、且草捆还没被撞散（未解绑）时才感叹；按距离自动提示会在远处提前播，已去掉。
        private void OnCollisionEnter2D(Collision2D collision) => TryObserveContact(collision);
        private void OnCollisionStay2D(Collision2D collision) => TryObserveContact(collision);

        private void TryObserveContact(Collision2D collision)
        {
            // 撞散（解绑）后不再提示。
            if (split || !isActiveAndEnabled || Time.time < nextContactAt) return;
            var player = collision.collider ? collision.collider.GetComponentInParent<PlayerActionController>() : null;
            if (!player && collision.rigidbody) player = collision.rigidbody.GetComponent<PlayerActionController>();
            if (!player || !player.isActiveAndEnabled) return;
            // 只有玩家正在操控角色走过去（行走中，或刚撞上弹回的瞬间）才提示；站着贴着不动不算。
            if (!player.IsActing && !player.IsWallStopping) return;
            // 必须是朝草捆方向走的接触；从上方落到草捆上（横向约 0）也允许。
            float dx = transform.position.x - player.transform.position.x;
            if (Mathf.Abs(dx) > .05f && Mathf.Sign(dx) != Mathf.Sign(player.WalkDirection)) return;
            // 正在冲锋时会被直接撞散，不需要再感叹。
            if (player.CanUseRunImpact) return;
            var ui = GamePresentation.PresentationRuntime.Instance;
            if (!ui || !ui.CanPresent || !ui.Scene || ui.Scene.player != player) return;
            // 让出正在展示的剧情与气泡，下一次接触再试。
            if (ui.Director.Active || ui.HeadVisible) return;
            nextContactAt = Time.time + ContactInterval;
            ReportObservation(player);
        }

        private void ReportObservation(Component player)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!observationLogged)
            {
                observationLogged = true;
                Debug.Log($"HayBundle {name}: 碰到草捆，上报 HayStackSeen", this);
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
