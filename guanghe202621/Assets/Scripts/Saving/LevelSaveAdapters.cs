using System;
using System.Collections.Generic;
using GameSaving;
using UnityEngine;

// 存档适配放在独立文件中；角色运动、物理连接、收集任务的原有实现保留。
namespace LevelKit
{
    public sealed partial class PlayerActionController
    {
        internal PlayerSaveData CaptureSave(Func<Component, string> key) => new PlayerSaveData {
            position = body.position, velocity = body.linearVelocity, returnPosition = returnPosition,
            facing = facing, running = IsActing && reaction == Reaction.None, checkpoint = key(checkpoint),
            jump = jumpEnabled, shoes = breakEnabled, cardboard = ItemUnlockManager.IsUnlocked(GameItemId.Cardboard)
        };

        internal void RestoreSave(PlayerSaveData data, Func<string, GameObject> resolve)
        {
            StopWalking(); EndConversation(); HideDialogue(); movingCamera = null;
            jumpEnabled = data.jump; breakEnabled = data.shoes;
            if (checkpoint) checkpoint.SetCurrent(false);
            var target = resolve(data.checkpoint);
            checkpoint = target ? target.GetComponent<Campfire>() : null;
            if (checkpoint) checkpoint.SetCurrent(true);
            returnPosition = data.returnPosition;
            body.simulated = true; body.position = data.position;
            transform.position = new Vector3(data.position.x, data.position.y, transform.position.z);
            body.linearVelocity = data.velocity; body.angularVelocity = 0f;
            fallPeak = data.position.y;
            lastPosition = data.position; lastPlayerClick = double.NegativeInfinity;
            facing = data.facing < 0 ? -1 : 1; walkDirection = facing; ApplyFacing();
            SetActing(data.running); SetWalkingAnimation(data.running);
            activeCameraRegion = null; UpdateCameraRegion(data.position, snap: true, force: true);
            ItemUnlockManager.SetUnlocked(GameItemId.Cardboard, data.cardboard);
            ItemUnlockManager.SetUnlocked(GameItemId.JumpKey, data.jump);
            ItemUnlockManager.SetUnlocked(GameItemId.Rocinante, data.shoes);
        }
    }

    public sealed partial class PlayerOpeningSequence
    {
        /// <summary>读档不再重复出屋或把角色留成透明、不可模拟状态。</summary>
        internal void CompleteForSaveLoad()
        {
            played = true; Finish();
            if (sprites != null && skeletons != null) SetOpacity(1f);
            enabled = false;
        }
    }

    public sealed partial class InnQuest
    {
        internal InnQuestSaveData CaptureSave(string id) => new InnQuestSaveData {
            id = id, stage = (int)stage, collected = collectedCount,
            episode = presentationEpisode, rewardReleased = rewardReleased, rewardFlying = rewardFlying
        };

        internal void RestoreSave(InnQuestSaveData data)
        {
            stage = (Stage)Mathf.Clamp(data.stage, 0, (int)Stage.Finished);
            collectedCount = Mathf.Clamp(data.collected, 0, 3);
            presentationEpisode = data.episode;
            presentation = string.IsNullOrEmpty(data.episode) ? null : GamePresentation.PresentationRuntime.Instance;
            rewardReleased = data.rewardReleased; rewardFlying = false;
            if (exitPassageCover) exitPassageCover.SetActive(stage != Stage.Finished);
            if (data.rewardFlying) { rewardReleased = false; ThrowReward(); }
        }
    }

    public sealed partial class BreakableBlock { internal bool SaveAsRemoved => breaking; }

    public sealed partial class ElevatorPlatform : ISaveGameParticipant
    {
        [Serializable] private sealed class ElevatorSaveState
        { public bool active, up, ending; public float speed, pause, ridden; }
        public string SaveKey => "level.elevator";
        public string CaptureSaveState() => JsonUtility.ToJson(new ElevatorSaveState {
            active = activated, up = goingUp, ending = endingRequested, speed = speed, pause = pauseRemaining, ridden = riddenMovementSeconds
        });
        public void RestoreSaveState(string json)
        {
            var data = JsonUtility.FromJson<ElevatorSaveState>(json);
            if (data == null) return;
            activated = data.active; goingUp = data.up; endingRequested = data.ending;
            speed = data.speed; pauseRemaining = data.pause; riddenMovementSeconds = data.ridden;
            RefreshChains();
        }
    }

    public sealed partial class BlockManipulation
    {
        internal bool SaveCaptureBlocked => held || heldPivot || joint;
        internal List<TapeSaveData> CaptureSave(Func<Component, string> key) => glue.CaptureSave(key);
        internal void RestoreSave(List<TapeSaveData> data, Func<string, GameObject> resolve)
        { Release(); glue.RestoreSave(data, resolve); }
    }

    internal sealed partial class BlockGlue
    {
        internal List<TapeSaveData> CaptureSave(Func<Component, string> key)
        {
            var result = new List<TapeSaveData>();
            foreach (var link in links)
            {
                if (!link.IsValid) continue;
                result.Add(new TapeSaveData {
                    source = key(link.Source), target = key(link.Target),
                    sourceCollider = Array.IndexOf(link.Source.GetComponents<Collider2D>(), link.Source),
                    targetCollider = Array.IndexOf(link.Target.GetComponents<Collider2D>(), link.Target),
                    anchor = link.Joint.anchor, connectedAnchor = link.Joint.connectedAnchor,
                    restAngle = link.RestAngle, platform = link.IsPlatform
                });
            }
            return result;
        }

        internal void RestoreSave(List<TapeSaveData> data, Func<string, GameObject> resolve)
        {
            for (int i = links.Count - 1; i >= 0; i--) RemoveLink(i);
            ClearCandidate();
            if (data == null) return;
            foreach (var state in data)
            {
                var sourceObject = resolve(state.source); var targetObject = resolve(state.target);
                if (!sourceObject || !targetObject) continue;
                var sources = sourceObject.GetComponents<Collider2D>(); var targets = targetObject.GetComponents<Collider2D>();
                if (state.sourceCollider < 0 || state.sourceCollider >= sources.Length || state.targetCollider < 0 || state.targetCollider >= targets.Length) continue;
                var source = sources[state.sourceCollider]; var target = targets[state.targetCollider];
                var body = source.attachedRigidbody; var connected = target.attachedRigidbody;
                if (!body || !source.isActiveAndEnabled || !target.isActiveAndEnabled) continue;
                var hinge = body.gameObject.AddComponent<HingeJoint2D>();
                hinge.autoConfigureConnectedAnchor = false; hinge.connectedBody = connected;
                hinge.anchor = state.anchor; hinge.connectedAnchor = state.connectedAnchor;
                hinge.useLimits = false; hinge.useMotor = false; hinge.enableCollision = state.platform;
                hinge.breakForce = hinge.breakTorque = Mathf.Infinity;
                var mark = CreateMark("Tape", body, configuredSprite ? Color.white : TapeColor);
                mark.transform.position = (BodyToWorld(body, state.anchor) + (connected ? BodyToWorld(connected, state.connectedAnchor) : state.connectedAnchor)) * .5f;
                var response = TapeResponse(body, connected);
                links.Add(new Link { Source = source, Target = target, BodyA = body, BlockB = state.platform ? null : connected,
                    IsPlatform = state.platform, Joint = hinge, Mark = mark, RestAngle = state.restAngle,
                    StiffnessScale = response.Stiffness, DampingScale = response.Damping });
            }
        }
    }
}
