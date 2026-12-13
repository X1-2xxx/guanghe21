using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace LevelKit
{
    [DisallowMultipleComponent, AddComponentMenu("Level Kit/Block Boundary")]
    public sealed class BlockBoundary : MonoBehaviour
    {
        [SerializeField, Min(0.1f)] private float radius = 8f;
        [SerializeField, InspectorName("移动范围中心偏移（世界坐标）"),
            Tooltip("相对初始位置的世界坐标偏移；仅改变移动范围，不改变越界后的归位位置。")]
        private Vector2 centerOffset;
        [SerializeField, Tooltip("Optional world-space rooms. The starting position selects one room for the lifetime of the block.")]
        private Rect[] rooms;
        [SerializeField, Min(0f), InspectorName("纵向边界余量（上下各加）")] private float verticalPadding;
        internal float VerticalPadding => verticalPadding;
        private Rect room;
        private Rect? originalFloor;
        private Vector2 floorSpawnFallback;
        private bool useRoom;
        private bool windmillRoom;
        private bool showWindmillOutline;
        private Vector3 BoundaryCenter => origin + (Vector3)centerOffset;
        [SerializeField, Min(0f)] private float warningDistance = 0.8f;
        [SerializeField, Min(0.05f)] private float warningSeconds = 0.65f;
        [SerializeField, Min(0.01f)] private float outlineWidth = 0.045f;
        [SerializeField] private Color outlineColor = new Color(1f, 0.7f, 0.23f, 0.92f);
        [SerializeField] private Material outlineMaterial;

        private const int Segments = 128;
        private const float WarningHysteresis = 0.08f;
        private readonly Vector3[] vertices = new Vector3[Segments];
        private readonly List<Collider2D> colliders = new List<Collider2D>();
        private readonly PhysicsShapeGroup2D shapes = new PhysicsShapeGroup2D();
        private Vector3 origin;
        private bool returnedWhileOutside;
        private bool wasNear;
        private float warningUntil;
        private LineRenderer outline;
        private Material generatedMaterial;

        internal void SetOrigin(Vector3 value)
        {
            origin = value;
            if (originalFloor is Rect floor)
            {
                room = ExpandVertically(floor);
                useRoom = true;
                return;
            }
            useRoom = FindRoom(value, out room);
            if (useRoom) room = ExpandVertically(room);
        }

        internal void BindToOriginalFloor(Vector2 bundleSpawn, Vector2 fallback, float padding)
        {
            verticalPadding = Mathf.Max(0f, padding);
            if (FindRoom(bundleSpawn, out var floor))
            {
                originalFloor = floor;
                floorSpawnFallback = floor.Contains(fallback) ? fallback : bundleSpawn;
            }
            SetOrigin(origin);
        }

        internal Vector2 ResolveSpawn(Vector2 position) =>
            originalFloor is Rect floor && !floor.Contains(position) ? floorSpawnFallback : position;

        internal void SetWindmillRoom(Rect area)
        {
            room = area;
            useRoom = true;
            windmillRoom = true;
        }

        private Rect ExpandVertically(Rect area)
        {
            area.yMin -= verticalPadding;
            area.yMax += verticalPadding;
            return area;
        }

        private bool FindRoom(Vector2 position, out Rect result)
        {
            if (rooms != null)
                foreach (var candidate in rooms)
                    if (candidate.Contains(position))
                    {
                        result = candidate;
                        return true;
                    }
            result = default;
            return false;
        }

        internal bool ShouldReturn(Rigidbody2D body, Rigidbody2D held)
        {
            bool canReturn = body && body.simulated && body.bodyType == RigidbodyType2D.Dynamic;
            bool isHeld = body == held;
            showWindmillOutline = windmillRoom && canReturn && isHeld;
            if (!canReturn) return false;
            if (held && !isHeld) warningUntil = 0f;
            Vector2 center = BoundaryCenter;
            float radiusSquared = radius * radius;
            float warningRadiusMargin = warningDistance + (wasNear ? WarningHysteresis : 0f);
            float warningRadius = Mathf.Max(0f, radius - warningRadiusMargin);
            bool isHeldNear = false;
            bool hasSolid = false;
            bool intersects = false;
            body.GetAttachedColliders(colliders);
            foreach (var collider in colliders)
            {
                if (!collider || !collider.isActiveAndEnabled || collider.isTrigger || collider.shapeCount == 0) continue;
                hasSolid = true;
                if (useRoom)
                {
                    // Keep control until the entire block has crossed a room edge.
                    var bounds = collider.bounds;
                    intersects |= bounds.max.x >= room.xMin && bounds.min.x <= room.xMax &&
                                  bounds.max.y >= room.yMin && bounds.min.y <= room.yMax;
                    isHeldNear |= !windmillRoom && isHeld && (bounds.min.x <= room.xMin + warningRadiusMargin ||
                        bounds.max.x >= room.xMax - warningRadiusMargin ||
                        bounds.min.y <= room.yMin + warningRadiusMargin ||
                        bounds.max.y >= room.yMax - warningRadiusMargin);
                    continue;
                }
                if (!intersects)
                    intersects = OverlapsRoundedBoundary(collider, center, radiusSquared);
                if (isHeld && !isHeldNear)
                    isHeldNear = ReachesWarningRadius(collider, center, warningRadius);
            }

            if (isHeldNear && !wasNear) warningUntil = Time.unscaledTime + warningSeconds;
            wasNear = isHeldNear;
            if (intersects) returnedWhileOutside = false;
            if (!hasSolid || intersects || returnedWhileOutside || MillBattle.ManagedBlock(body)) return false;
            returnedWhileOutside = true;
            return true;
        }

        private bool OverlapsRoundedBoundary(Collider2D collider, Vector2 center, float radiusSquared)
        {
            if (DistanceToAxis(collider.ClosestPoint(center), center) <= radiusSquared) return true;
            if (verticalPadding <= 0f) return false;
            // Check the nearest horizontal slice as well for long or tilted blocks.
            var sample = new Vector2(center.x, Mathf.Clamp(collider.bounds.center.y,
                center.y - verticalPadding, center.y + verticalPadding));
            return DistanceToAxis(collider.ClosestPoint(sample), center) <= radiusSquared;
        }

        private float DistanceToAxis(Vector2 point, Vector2 center)
        {
            Vector2 delta = point - center;
            float y = Mathf.Max(0f, Mathf.Abs(delta.y) - verticalPadding);
            return delta.x * delta.x + y * y;
        }

        private bool ReachesWarningRadius(Collider2D collider, Vector2 center, float warningRadius)
        {
            collider.GetShapes(shapes);
            var matrix = shapes.localToWorldMatrix;
            for (int index = 0; index < shapes.shapeCount; index++)
            {
                var shape = shapes.GetShape(index);
                float limit = warningRadius - shape.radius;
                if (limit <= 0f) return true;
                float limitSquared = limit * limit;
                for (int vertex = 0; vertex < shape.vertexCount; vertex++)
                {
                    Vector2 point = matrix.MultiplyPoint3x4(shapes.GetShapeVertex(index, vertex));
                    if (DistanceToAxis(point, center) >= limitSquared) return true;
                }
            }
            return false;
        }

        private void LateUpdate()
        {
            float remaining = warningUntil - Time.unscaledTime;
            if (!showWindmillOutline && remaining <= 0f)
            {
                if (outline) outline.enabled = false;
                return;
            }

            if (!outline) CreateOutline();
            if (useRoom)
            {
                outline.SetPosition(0, new Vector3(room.xMin, room.yMin, origin.z));
                outline.SetPosition(1, new Vector3(room.xMax, room.yMin, origin.z));
                outline.SetPosition(2, new Vector3(room.xMax, room.yMax, origin.z));
                outline.SetPosition(3, new Vector3(room.xMin, room.yMax, origin.z));
            }
            else
            {
                for (int i = 0; i < vertices.Length; i++) vertices[i] = CirclePoint(BoundaryCenter, radius, i);
                outline.SetPositions(vertices);
            }
            var color = outlineColor;
            if (!showWindmillOutline)
                color.a *= Mathf.Clamp01(remaining / Mathf.Min(0.18f, warningSeconds));
            outline.startColor = outline.endColor = color;
            outline.enabled = true;
        }

        private void OnDisable()
        {
            returnedWhileOutside = false;
            wasNear = false;
            showWindmillOutline = false;
            warningUntil = 0f;
            if (outline) outline.enabled = false;
        }

        private void OnDestroy()
        {
            if (outline) Destroy(outline.gameObject);
            if (generatedMaterial) Destroy(generatedMaterial);
        }

        private void CreateOutline()
        {
            var visual = new GameObject("Block Boundary Outline") { layer = gameObject.layer };
            visual.transform.SetParent(transform, false);
            outline = visual.AddComponent<LineRenderer>();
            outline.loop = true;
            outline.useWorldSpace = true;
            outline.positionCount = useRoom ? 4 : Segments;
            outline.startWidth = outline.endWidth = outlineWidth;
            outline.sortingLayerName = "Interaction";
            outline.sortingOrder = 1;
            outline.shadowCastingMode = ShadowCastingMode.Off;
            outline.receiveShadows = false;
            outline.sharedMaterial = outlineMaterial;
            if (!outlineMaterial)
            {
                var shader = GraphicsSettings.currentRenderPipeline
                    ? Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") : null;
                if (!shader) shader = Shader.Find("Sprites/Default");
                if (shader)
                {
                    generatedMaterial = new Material(shader);
                    outline.sharedMaterial = generatedMaterial;
                }
            }
        }

        private void OnDrawGizmosSelected()
        {
            var old = Gizmos.color;
            Gizmos.color = outlineColor;
            Vector3 center = (Application.isPlaying && TryGetComponent<ManipulableBlock>(out _) ? origin : transform.position) + (Vector3)centerOffset;
            Rect area = room;
            if ((Application.isPlaying && useRoom) ||
                FindRoom(Application.isPlaying ? origin : transform.position, out area))
            {
                if (!Application.isPlaying) area = ExpandVertically(area);
                Gizmos.DrawWireCube(new Vector3(area.center.x, area.center.y, center.z),
                    new Vector3(area.width, area.height, 0f));
                Gizmos.color = old;
                return;
            }
            var previous = CirclePoint(center, radius, Segments - 1);
            for (int i = 0; i < Segments; i++)
            {
                var point = CirclePoint(center, radius, i);
                Gizmos.DrawLine(previous, point);
                previous = point;
            }
            Gizmos.color = old;
        }

        private Vector3 CirclePoint(Vector3 center, float radius, int index)
        {
            float angle = index * (2f * Mathf.PI / Segments);
            float sine = Mathf.Sin(angle);
            return center + new Vector3(Mathf.Cos(angle) * radius, sine * radius + Mathf.Sign(sine) * verticalPadding, 0f);
        }
    }
}
