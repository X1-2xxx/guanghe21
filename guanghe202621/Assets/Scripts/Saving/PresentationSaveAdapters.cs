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
            resetHintVisible = host.storyView.resetHint && host.storyView.resetHint.gameObject.activeSelf,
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
                    host.storyView.BeginEpisode(episode.showInnkeeper || episode.showPrincess, host.library.ResolveHeroPortrait(StoryExpression.NeutralClosedMouth),
                        episode.showPrincess ? host.library.ResolvePrincessPortrait(PrincessExpression.Talking) : host.library.ResolveInnkeeperPortrait(InnkeeperExpression.Normal),
                        episode.hidePrincessUntilSpoken);
                    saveDialogueStep = episode.steps.Find(item => item.id == data.lastDialogueStep);
                    if (saveDialogueStep != null)
                    {
                        bool resetDialogue = episode.id == "village.opening" && saveDialogueStep.id is "s018_part2" or "s019";
                        string rememberedLine = resetDialogue ? host.storyView.WrapDialogue(saveDialogueStep.text) : data.lastDialogueLine;
                        host.storyView.RememberDialogue(rememberedLine, saveDialogueStep.speaker, host.library.ResolvePortrait(saveDialogueStep));
                    }
                    // Saves created while the temporary ending slides were showing continue into the animated ending.
                    string savedStep = data.step;
                    if (episode.id == "mill.rescue" && savedStep is "ending_slide1" or "ending_slide2" or "ending_slide3")
                        savedStep = "final_end";
                    string node = episode.steps.Exists(item => item.id == savedStep) ? savedStep : episode.entry;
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
        internal string WrapDialogue(string text) => LayoutFor(dialogueText).Wrap(text);
        internal int SavePage => pageIndex;
    }

    public sealed partial class PresentationRuntime
    {
        internal PresentationSaveData CaptureSave() => new PresentationSaveData {
            pendingCliffReply = pendingCliffReply, story = Director.CaptureSave(), midstop = flag_taught_midstop, underfoot = flag_taught_underfoot_lock, runLock = flag_taught_run_lock, stackLaunch = flag_taught_stack_launch,
            runup = flag_taught_runup, brokenWallOnce = flag_broken_wall_once, runupHint = runupHintActive, airStop = flag_taught_air_stop,
            resetUnlocked = resetTutorialUnlocked, began = began, forcedRun = forcedRun, villageSunk = villageSunk,
            openingReset = openingReset, jumpAcquired = jumpAcquired, wallBroken = wallBroken, actorHeld = actorHeld,
            pendingBridge = pendingBridgeIntroduction, pendingDiscovery = pendingJumpDiscovery,
            onceBarks = new List<string>(onceBarks)
        };

        internal void RestoreSave(PresentationSaveData data)
        {
            CancelCurrentStory(); HoldActor(false);
            flag_taught_midstop = data.midstop; flag_taught_underfoot_lock = data.underfoot; flag_taught_run_lock = data.runLock;
            flag_taught_stack_launch = data.stackLaunch;
            flag_taught_air_stop = data.airStop;
            innPillowBounceFrame = -1; pendingInnAirStopHint = false;
            flag_taught_runup = data.runup; flag_broken_wall_once = data.brokenWallOnce; runupHintActive = data.runupHint;
            began = data.began; resetTutorialUnlocked = data.resetUnlocked; villageSunk = data.villageSunk;
            openingReset = data.openingReset; jumpAcquired = data.jumpAcquired; wallBroken = data.wallBroken;
            pendingBridgeIntroduction = data.pendingBridge; pendingJumpDiscovery = data.pendingDiscovery;
            bridgeArrivalFrame = jumpDiscoveryFrame = Time.frameCount;
            onceBarks.Clear(); if (data.onceBarks != null) foreach (var id in data.onceBarks) onceBarks.Add(id);
            pendingCliffReply = data.pendingCliffReply;
            Director.RestoreSave(data.story);
            forcedRun = data.forcedRun;
            // 提示在对白中已经出现，早于只允许重置的阶段。兼容没有显隐字段的旧存档。
            storyView.SetResetHint(Director.ResetOnly || data.story?.resetHintVisible == true);
            bool retiredEpisode = data.story?.episode is "field.domino.hint" or LegacyDominoEpisode or
                "village.left.turn" or "village.left.sign" or "village.left.second" or "village.left.again";
            if (forcedRun) { HoldActor(false); Scene.player.RunForPresentation(1); }
            else HoldActor(data.actorHeld && !retiredEpisode);
            previousPosition = body.position; stationarySeconds = 0f; lastInput = Time.unscaledTime;
            nextRunupHintAt = Time.time + 1.5f;
            if (cameraAnchor && Scene.levelCamera) cameraAnchor.Capture(Scene.levelCamera, Scene.player.transform);
        }
    }
}
