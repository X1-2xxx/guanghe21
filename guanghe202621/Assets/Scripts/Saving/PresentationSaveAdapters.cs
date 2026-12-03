using System.Collections.Generic;
using GameSaving;
using UnityEngine;

namespace GamePresentation
{
    public sealed partial class StoryDirector
    {
        internal StorySaveData CaptureSave() => new StorySaveData {
            completed = new List<string>(completed), scheduled = new List<string>(scheduled),
            pending = new List<string>(pending), received = new List<string>(received),
            episode = EpisodeId, step = delayedEntry ?? StepId, resetOnly = ResetOnly,
            lastDialogueStep = saveDialogueStep?.id, lastDialogueLine = host.storyView.SaveLastLine, page = host.storyView.SavePage
        };

        internal void RestoreSave(StorySaveData data)
        {
            Clear();
            if (data == null) return;
            if (data.completed != null) foreach (var id in data.completed) completed.Add(id);
            if (data.scheduled != null) foreach (var id in data.scheduled) scheduled.Add(id);
            if (data.received != null) foreach (var id in data.received) received.Add(id);
            if (data.pending != null) foreach (var id in data.pending) if (host.library.FindEpisode(id) != null) pending.Enqueue(id);
            if (!string.IsNullOrEmpty(data.episode))
            {
                episode = host.library.FindEpisode(data.episode);
                if (episode != null)
                {
                    host.storyView.BeginEpisode(episode.showInnkeeper, host.library.ResolveHeroPortrait(StoryExpression.NeutralClosedMouth),
                        host.library.ResolveInnkeeperPortrait(InnkeeperExpression.Normal));
                    saveDialogueStep = episode.steps.Find(item => item.id == data.lastDialogueStep);
                    if (saveDialogueStep != null) host.storyView.RememberDialogue(data.lastDialogueLine, saveDialogueStep.speaker, host.library.ResolvePortrait(saveDialogueStep));
                    string node = episode.steps.Exists(item => item.id == data.step) ? data.step : episode.entry;
                    Enter(node, true);
                    for (int i = 0; i < Mathf.Clamp(data.page, 0, 512); i++) if (!host.storyView.TryAdvanceTextPage()) break;
                }
            }
            ResetOnly = data.resetOnly;
        }
    }

    public sealed partial class StoryPanelView
    {
        internal string SaveLastLine => lastLine;
        internal int SavePage => pageIndex;
    }

    public sealed partial class PresentationRuntime
    {
        internal PresentationSaveData CaptureSave() => new PresentationSaveData {
            story = Director.CaptureSave(), midstop = flag_taught_midstop, underfoot = flag_taught_underfoot_lock, runLock = flag_taught_run_lock,
            resetUnlocked = resetTutorialUnlocked, began = began, forcedRun = forcedRun, villageSunk = villageSunk,
            openingReset = openingReset, jumpAcquired = jumpAcquired, wallBroken = wallBroken, actorHeld = actorHeld,
            pendingBridge = pendingBridgeIntroduction, pendingJump = pendingJumpIntroduction, pendingDiscovery = pendingJumpDiscovery,
            onceBarks = new List<string>(onceBarks)
        };

        internal void RestoreSave(PresentationSaveData data)
        {
            CancelCurrentStory(); HoldActor(false);
            flag_taught_midstop = data.midstop; flag_taught_underfoot_lock = data.underfoot; flag_taught_run_lock = data.runLock;
            began = data.began; resetTutorialUnlocked = data.resetUnlocked; villageSunk = data.villageSunk;
            openingReset = data.openingReset; jumpAcquired = data.jumpAcquired; wallBroken = data.wallBroken;
            pendingBridgeIntroduction = data.pendingBridge; pendingJumpIntroduction = data.pendingJump; pendingJumpDiscovery = data.pendingDiscovery;
            bridgeArrivalFrame = jumpArrivalFrame = jumpDiscoveryFrame = Time.frameCount;
            onceBarks.Clear(); if (data.onceBarks != null) foreach (var id in data.onceBarks) onceBarks.Add(id);
            Director.RestoreSave(data.story);
            forcedRun = data.forcedRun;
            storyView.SetResetHint(Director.ResetOnly);
            if (forcedRun) { HoldActor(false); Scene.player.RunForPresentation(1); }
            else HoldActor(data.actorHeld);
            previousPosition = body.position; stationarySeconds = 0f; lastInput = Time.unscaledTime;
            if (cameraAnchor && Scene.levelCamera) cameraAnchor.Capture(Scene.levelCamera, Scene.player.transform);
        }
    }
}
