using UnityEngine;
namespace LevelKit
{
    // Reuse the same scene objects so save slots can identify every growth site.
    public sealed class MillObstacle : MonoBehaviour, IBreakable
    {
        public bool onBlade;
        float age, broken;
        SpriteRenderer art;
        BoxCollider2D box;
        internal BoxCollider2D Box => box ? box : box = GetComponent<BoxCollider2D>();
        void OnEnable()
        {
            art = GetComponentInChildren<SpriteRenderer>(true);
            age = broken = 0;
            Box.enabled = false;
            art.enabled = true;
            art.color = new Color(1,1,1,.35f);
        }
        void FixedUpdate()
        {
            if (broken > 0)
            {
                broken -= Time.fixedDeltaTime;
                art.enabled = Mathf.FloorToInt(broken * 18) % 2 == 0;
                if (broken <= 0) gameObject.SetActive(false);
                return;
            }
            if (Box.enabled) return;
            age += Time.fixedDeltaTime;
            if (age < .55f) return;
            if (!Clear()) { gameObject.SetActive(false); return; }
            art.color = Color.white;
            Box.enabled = true;
        }
        internal bool Clear()
        {
            Vector2 size = Vector2.Scale(Box.size, transform.lossyScale);
            foreach (var c in Physics2D.OverlapBoxAll(transform.TransformPoint(Box.offset), size*.96f, transform.eulerAngles.z))
                if (!c.isTrigger && c != Box && !c.GetComponent<MillSurface>() &&
                    (c.attachedRigidbody || c.GetComponent<MillObstacle>())) return false;
            return true;
        }
        public bool TryBreak(PlayerActionController attacker, Vector2 point, Vector2 direction)
        {
            if (!attacker || !attacker.CanUseRunImpact || !Box.enabled) return false;
            Box.enabled = false;
            broken = .26f;
            GamePresentation.PresentationEvents.Report(GamePresentation.PlayEvent.WallBroken, attacker, this);
            return true;
        }
    }
}

