using System;
using Spine.Unity;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Plays the three authored Spine acts and returns to the menu after the final shot.</summary>
[DisallowMultipleComponent]
public sealed class EndingClickSequence : MonoBehaviour
{
    internal const string ScenePath = "Assets/Scenes/EndingPreview.unity";
    private const string MenuScenePath = "Assets/Scenes/Main.unity";

    public enum Act { One, Two, Three }

    [Serializable]
    public sealed class Step
    {
        public Act act;
        public string animationName;
    }

    [SerializeField] private SkeletonAnimation actOne;
    [SerializeField] private SkeletonDataAsset actTwoData;
    [SerializeField] private SkeletonDataAsset actThreeData;
    [SerializeField] private Step[] steps =
    {
        new Step { act = Act.One, animationName = "one_start" },
        new Step { act = Act.One, animationName = "one_End" },
        new Step { act = Act.Two, animationName = "Two_Start" },
        new Step { act = Act.Two, animationName = "two_start2" },
        new Step { act = Act.Two, animationName = "Two_End" },
        new Step { act = Act.Three, animationName = "Tree_start" },
        new Step { act = Act.Three, animationName = "Tree_start2" },
        new Step { act = Act.Three, animationName = "Tree_end" }
    };

    private SkeletonAnimation actTwo;
    private SkeletonAnimation actThree;
    private SkeletonAnimation currentActor;
    private int currentStep = -1;
    private bool launchedFromGame, returning;
    private float subtitleCueTime = float.PositiveInfinity;

    private void Start()
    {
        if (!actOne || !actTwoData || !actThreeData)
        {
            Debug.LogError("EndingClickSequence: 请绑定 Act one SkeletonAnimation，以及 Act Two、Act Three 的 SkeletonDataAsset。", this);
            enabled = false;
            return;
        }

        actTwo = CreateActor(actTwoData, "Act Two Spine", new Vector3(-0.6029f, -0.02f, 0f));
        actThree = CreateActor(actThreeData, "Act Three Spine", new Vector3(-0.6029f, 0.0114f, 0f));
        launchedFromGame = GameStateManager.Current == GameState.Victory;
        var audio = GetComponent<AudioManager>() ?? gameObject.AddComponent<AudioManager>();
        if (launchedFromGame) audio.PlayEndingMusic();
        PlayStep(0);
    }

    private static SkeletonAnimation CreateActor(SkeletonDataAsset data, string actorName, Vector3 position)
    {
        var components = SkeletonAnimation.NewSkeletonAnimationGameObject(data);
        components.skeletonRenderer.gameObject.name = actorName;
        components.skeletonRenderer.transform.position = position;
        components.skeletonAnimation.loop = false;
        components.skeletonAnimation.gameObject.SetActive(false);
        return components.skeletonAnimation;
    }

    private void Update()
    {
        if (SceneTransitionManager.Instance && SceneTransitionManager.Instance.IsTransitioning) return;
        bool clicked = Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
        var keyboard = Keyboard.current;
        bool advancedByKeyboard = keyboard != null &&
            (keyboard.spaceKey.wasPressedThisFrame || keyboard.enterKey.wasPressedThisFrame);
        if (clicked || advancedByKeyboard) Advance();
    }

    public void Advance()
    {
        if (returning || !currentActor || currentStep < 0) return;
        var track = currentActor.AnimationState.GetTrack(0);
        if (track != null && !track.IsComplete)
        {
            track.TrackTime = track.AnimationEnd - track.AnimationStart;
            currentActor.AnimationState.Apply(currentActor.Skeleton);
            currentActor.Skeleton.UpdateWorldTransform(Spine.Physics.Update);
            return;
        }

        if (currentStep + 1 < steps.Length) PlayStep(currentStep + 1);
        else if (launchedFromGame) returning = SceneTransitionManager.Create().TryLoadSceneSingle(MenuScenePath);
    }

    private void LateUpdate()
    {
        if (float.IsPositiveInfinity(subtitleCueTime) || !currentActor) return;
        var track = currentActor.AnimationState.GetTrack(0);
        if (track == null || track.AnimationTime < subtitleCueTime) return;

        subtitleCueTime = float.PositiveInfinity;
        GameEventCenter.RequestSfx(GameplaySfx.EndingSubtitle);
    }

    private void PlayStep(int stepIndex)
    {
        Step step = steps[stepIndex];
        if (step == null || string.IsNullOrWhiteSpace(step.animationName))
        {
            Debug.LogError($"EndingClickSequence: 第 {stepIndex + 1} 步没有动画名。", this);
            return;
        }

        SkeletonAnimation nextActor = step.act switch
        {
            Act.One => actOne,
            Act.Two => actTwo,
            Act.Three => actThree,
            _ => null
        };
        if (!nextActor)
        {
            Debug.LogError($"EndingClickSequence: 第 {stepIndex + 1} 步没有绑定对应骨骼。", this);
            return;
        }

        if (currentActor && currentActor != nextActor)
            currentActor.gameObject.SetActive(false);

        if (!nextActor.gameObject.activeSelf)
            nextActor.gameObject.SetActive(true);

        nextActor.Initialize(false);
        if (!nextActor.IsValid || nextActor.Skeleton.Data.FindAnimation(step.animationName) == null)
        {
            Debug.LogError($"EndingClickSequence: {step.act} 中找不到动画“{step.animationName}”。", nextActor);
            return;
        }

        // Each click-through segment is authored as a standalone shot. Clear the
        // previous track and restore setup pose so unkeyed slots cannot leak
        // attachment state into the next shot.
        nextActor.AnimationState.ClearTracks();
        nextActor.Skeleton.SetupPose();
        nextActor.AnimationState.SetAnimation(0, step.animationName, false);
        currentActor = nextActor;
        currentStep = stepIndex;

        bool opensAct = stepIndex == 0 || steps[stepIndex - 1]?.act != step.act;
        bool closesAct = stepIndex == steps.Length - 1 || steps[stepIndex + 1]?.act != step.act;
        if (opensAct || closesAct) GameEventCenter.RequestSfx(GameplaySfx.PauseMenuOpen);

        // 第二、三幕的后半段也有独立字幕，音效对准 Spine 中文字开始展开的时刻。
        subtitleCueTime = step.animationName switch
        {
            "one_start" => 1.03f,
            "Two_Start" => 1.66f,
            "two_start2" => .20f,
            "Tree_start" => 1.30f,
            "Tree_start2" => .17f,
            _ => float.PositiveInfinity
        };
    }
}
