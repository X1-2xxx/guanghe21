using System;
using System.Collections.Generic;
using GamePresentation;
using LevelKit;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GameSaving
{
    /// <summary>连接现有玩法与纯数据存档；先建立场景对象目录，销毁后的拾取物也能记为已移除。</summary>
    internal sealed class SaveSceneBridge
    {
        private sealed class Entry { internal string id; internal GameObject item; }
        private readonly List<Entry> objects = new List<Entry>();
        private readonly List<Entry> looseHay = new List<Entry>();
        private readonly List<HayBundle> bundles = new List<HayBundle>();
        private readonly Dictionary<GameObject, string> keys = new Dictionary<GameObject, string>();
        private readonly Dictionary<string, GameObject> items = new Dictionary<string, GameObject>();
        private readonly List<InnQuest> quests = new List<InnQuest>();
        private readonly List<BlockManipulation> controls = new List<BlockManipulation>();
        private readonly List<MonoBehaviour> participants = new List<MonoBehaviour>();
        internal Scene Scene { get; }
        internal PlayerActionController Player { get; }
        internal GameFlowTemplate Flow { get; }

        internal SaveSceneBridge(Scene scene)
        {
            Scene = scene;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var node in root.GetComponentsInChildren<Transform>(true))
                {
                    string id = MakeKey(node);
                    keys[node.gameObject] = id; items[id] = node.gameObject;
                    if (!Player && node.TryGetComponent<PlayerActionController>(out var player)) Player = player;
                    if (!Flow && node.TryGetComponent<GameFlowTemplate>(out var flow)) Flow = flow;
                    if (node.TryGetComponent<InnQuest>(out var quest)) quests.Add(quest);
                    if (node.TryGetComponent<HayBundle>(out var bundle)) bundles.Add(bundle);
                    if (node.TryGetComponent<BlockManipulation>(out var manipulation)) controls.Add(manipulation);
                    foreach (var behaviour in node.GetComponents<MonoBehaviour>()) if (behaviour is ISaveGameParticipant) participants.Add(behaviour);
                }
            // A refreshed bridge can discover pieces that already spawned. Index them only by bundle ID.
            foreach (var bundle in bundles)
                for (int i = 0; i < bundle.LoosePieceCount; i++)
                {
                    var piece = bundle.GetLoosePiece(i);
                    if (!piece) continue;
                    foreach (var node in piece.GetComponentsInChildren<Transform>(true))
                        if (keys.Remove(node.gameObject, out var id)) items.Remove(id);
                }
            foreach (var pair in keys)
            {
                var item = pair.Key;
                if (Player && (item.transform == Player.transform || item.transform.IsChildOf(Player.transform))) continue;
                if (item.GetComponent<Collider2D>() || item.GetComponent<Rigidbody2D>() || item.GetComponent<InnQuestItem>() ||
                    item.GetComponent<JumpPickup>() || item.GetComponent<BreakPickup>() || item.GetComponent<BreakableBlock>())
                    objects.Add(new Entry { id = pair.Value, item = item });
            }
        }

        internal bool CanCapture => Player && Flow && !Player.IsRespawning &&
            !PlayerOpeningSequence.BlocksGameplayInput(Player) && !controls.Exists(control => control && control.SaveCaptureBlocked);

        private static string MakeKey(Transform node)
        {
            string id = string.Empty;
            for (var current = node; current; current = current.parent)
            {
                // DontDestroyOnLoad 管理器会影响根物体的绝对顺序；只对同名兄弟编号。
                // 唯一名称物体不会因 UI 或管理器插入、移除而错配。
                int sameNameBefore = 0;
                if (current.parent)
                {
                    for (int i = 0; i < current.GetSiblingIndex(); i++)
                        if (current.parent.GetChild(i).name == current.name) sameNameBefore++;
                }
                else foreach (var root in current.gameObject.scene.GetRootGameObjects())
                    if (root.transform.GetSiblingIndex() < current.GetSiblingIndex() && root.name == current.name) sameNameBefore++;
                id = current.name.Replace("%", "%25").Replace("/", "%2F") + "#" + sameNameBefore + "/" + id;
            }
            return id;
        }
        private string Key(Component component) => component && keys.TryGetValue(component.gameObject, out var id) ? id : string.Empty;
        private GameObject Resolve(string id) => !string.IsNullOrEmpty(id) && items.TryGetValue(id, out var item) ? item : null;

        // Loose hay is spawned as siblings of its bundle, so it needs IDs independent of scene order.
        private void RefreshLooseHay()
        {
            foreach (var entry in looseHay)
            {
                keys.Remove(entry.item);
                items.Remove(entry.id);
            }
            looseHay.Clear();
            foreach (var bundle in bundles)
            {
                if (!bundle || !bundle.IsSplit) continue;
                string prefix = Key(bundle) + "$loose-hay/";
                for (int i = 0; i < bundle.LoosePieceCount; i++)
                {
                    var piece = bundle.GetLoosePiece(i);
                    if (!piece) continue;
                    string id = prefix + i;
                    keys.Add(piece, id);
                    items.Add(id, piece);
                    looseHay.Add(new Entry { id = id, item = piece });
                }
            }
        }

        internal SaveGameData Capture(double seconds, int chapter)
        {
            RefreshLooseHay();
            var runtime = PresentationRuntime.Instance;
            var data = new SaveGameData {
                scenePath = Scene.path, savedAtUtc = DateTime.UtcNow.ToString("O"), playSeconds = seconds, chapter = chapter,
                player = Player.CaptureSave(Key), presentation = runtime && runtime.Scene && runtime.Scene.gameObject.scene == Scene ? runtime.CaptureSave() : new PresentationSaveData()
            };
            foreach (var entry in objects) data.world.Add(CaptureWorld(entry));
            foreach (var entry in looseHay)
            {
                var state = CaptureWorld(entry);
                var block = entry.item.GetComponent<ManipulableBlock>();
                state.spawnPosition = block.InitialPosition;
                state.spawnRotation = block.InitialRotation;
                data.world.Add(state);
            }
            foreach (var control in controls) if (control)
                foreach (var tape in control.CaptureSave(Key)) { tape.owner = Key(control); data.tapes.Add(tape); }
            foreach (var quest in quests) if (quest) data.quests.Add(quest.CaptureSave(Key(quest)));
            foreach (var behaviour in participants)
                if (behaviour && behaviour is ISaveGameParticipant participant)
                    data.participants.Add(new ParticipantSaveData { id = Key(behaviour), key = participant.SaveKey, json = participant.CaptureSaveState() });
            return data;
        }

        private static WorldObjectSaveData CaptureWorld(Entry entry)
        {
            var item = entry.item;
            var state = new WorldObjectSaveData { id = entry.id, active = item && item.activeSelf };
            if (item)
            {
                state.position = item.transform.position; state.rotation = item.transform.rotation; state.scale = item.transform.localScale;
                if ((item.TryGetComponent<BreakableBlock>(out var broken) && broken.SaveAsRemoved) ||
                    (item.TryGetComponent<HayBundle>(out var bundle) && bundle.IsSplit)) state.active = false;
                var colliders = item.GetComponents<Collider2D>(); var renderers = item.GetComponents<SpriteRenderer>();
                state.colliders = Array.ConvertAll(colliders, collider => collider.enabled);
                state.renderers = Array.ConvertAll(renderers, renderer => renderer.enabled);
                if (item.TryGetComponent<Rigidbody2D>(out var body))
                {
                    // 插值渲染的 Transform 可能落后一个物理帧，必须以刚体坐标为准。
                    state.position = new Vector3(body.position.x, body.position.y, item.transform.position.z);
                    var angles = item.transform.eulerAngles; angles.z = body.rotation; state.rotation = Quaternion.Euler(angles);
                    state.hasBody = true; state.velocity = body.linearVelocity; state.angularVelocity = body.angularVelocity;
                    state.bodyType = (int)body.bodyType; state.constraints = (int)body.constraints;
                    state.gravity = body.gravityScale; state.simulated = body.simulated;
                }
            }
            return state;
        }

        private void RestoreLooseHay(List<WorldObjectSaveData> world)
        {
            var states = new Dictionary<string, WorldObjectSaveData>();
            foreach (var state in world)
                if (!string.IsNullOrEmpty(state.id)) states[state.id] = state;

            foreach (var bundle in bundles)
            {
                if (!bundle || !states.TryGetValue(Key(bundle), out var state) || !state.hasBody) continue;
                // Older saves only recorded the bundle itself. Its non-simulated body also covers rope blink saves.
                if (!state.active || !state.simulated) bundle.RestoreSplit(state.position, state.rotation);
                else if (bundle.IsSplit) bundle.RestoreBundle();
            }
            RefreshLooseHay();
            foreach (var entry in looseHay)
                if (states.TryGetValue(entry.id, out var state))
                    entry.item.GetComponent<ManipulableBlock>().RestoreSpawnPose(state.spawnPosition, state.spawnRotation);
        }

        internal void Restore(SaveGameData data)
        {
            RestoreLooseHay(data.world);
            var savedTreeIds = new HashSet<string>();
            if (data.participants != null)
                foreach (var state in data.participants)
                    if (state.key == DominoTree.SaveStateKey) savedTreeIds.Add(state.id);
            foreach (var root in Scene.GetRootGameObjects())
                foreach (var opening in root.GetComponentsInChildren<PlayerOpeningSequence>(true)) opening.CompleteForSaveLoad();
            foreach (var state in data.world)
            {
                var item = Resolve(state.id);
                if (!item) continue;
                item.SetActive(state.active && !(item.TryGetComponent<HayBundle>(out var bundle) && bundle.IsSplit));
                if (!state.active && state.colliders == null && state.renderers == null && !state.hasBody) continue;
                item.transform.SetPositionAndRotation(state.position, state.rotation);
                item.transform.localScale = state.scale;
                var colliders = item.GetComponents<Collider2D>(); var renderers = item.GetComponents<SpriteRenderer>();
                // MillBattle disables its blades at the finale. Keep the scene colliders available while restoring tape joints.
                for (int i = 0; state.colliders != null && i < Math.Min(colliders.Length, state.colliders.Length); i++)
                    if (!MillBattle.OwnsBladeCollider(colliders[i])) colliders[i].enabled = state.colliders[i];
                for (int i = 0; state.renderers != null && i < Math.Min(renderers.Length, state.renderers.Length); i++) renderers[i].enabled = state.renderers[i];
                if (state.hasBody && item.TryGetComponent<Rigidbody2D>(out var body))
                {
                    body.bodyType = (RigidbodyType2D)state.bodyType; body.constraints = (RigidbodyConstraints2D)state.constraints;
                    body.gravityScale = state.gravity; body.simulated = state.simulated;
                    body.position = state.position; body.rotation = state.rotation.eulerAngles.z;
                    body.linearVelocity = state.velocity; body.angularVelocity = state.angularVelocity;
                    if (item.TryGetComponent<HingedBlock>(out var hinge)) hinge.HoldCurrentAngle();
                    if (item.TryGetComponent<DominoTree>(out var tree) && !savedTreeIds.Contains(state.id))
                        tree.RestoreFromSavedPose();
                }
            }
            Physics2D.SyncTransforms();
            Player.RestoreSave(data.player, Resolve);
            foreach (var control in controls) if (control)
                control.RestoreSave(data.tapes.FindAll(tape => tape.owner == Key(control) || (string.IsNullOrEmpty(tape.owner) && control == controls[0])), Resolve);
            var runtime = PresentationRuntime.Instance;
            if (runtime && runtime.Scene && runtime.Scene.gameObject.scene == Scene) runtime.RestoreSave(data.presentation);
            foreach (var state in data.quests)
            {
                var item = Resolve(state.id);
                if (item && item.TryGetComponent<InnQuest>(out var quest)) quest.RestoreSave(state);
            }
            if (data.participants != null) foreach (var state in data.participants)
            {
                var item = Resolve(state.id);
                if (!item) continue;
                foreach (var behaviour in item.GetComponents<MonoBehaviour>())
                    if (behaviour is ISaveGameParticipant participant && participant.SaveKey == state.key) participant.RestoreSaveState(state.json);
            }
            Physics2D.SyncTransforms();
        }
    }
}
