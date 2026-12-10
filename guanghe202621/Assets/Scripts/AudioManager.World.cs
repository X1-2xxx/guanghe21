using LevelKit;
using UnityEngine;

public sealed partial class AudioManager
{
    private AudioSource liftSource, sleepSource;
    private ElevatorPlatform lift;
    private PrincessPerformance princess;
    private float nextLookup;
    private bool endingTrack;
    private float musicEnvelope = 1f;

    private void LateUpdate()
    {
        if (!library) return;
        var state = GameStateManager.Current;
        if (state != GameState.Playing)
        {
            if (state == GameState.Paused)
            {
                if (liftSource && liftSource.isPlaying) liftSource.Pause();
                if (sleepSource && sleepSource.isPlaying) sleepSource.Pause();
            }
            else StopAmbience();
            return;
        }

        var host = GamePresentation.PresentationRuntime.Instance;
        var director = host ? host.Director : null;
        UpdateEndingMusic(director != null && director.UsesEndingMusic && library.endingMusic);

        if ((!lift || !princess) && Time.unscaledTime >= nextLookup)
        {
            if (!lift) lift = FindAnyObjectByType<ElevatorPlatform>();
            if (!princess) princess = FindAnyObjectByType<PrincessPerformance>();
            nextLookup = Time.unscaledTime + 1f;
        }

        var view = Camera.main;
        bool moving = lift && lift.isActiveAndEnabled && lift.PlatformVelocity.sqrMagnitude > .000001f;
        bool frozen = Time.timeScale <= 0f || (director != null && director.WorldPaused);
        if (moving && frozen)
        {
            if (liftSource && liftSource.isPlaying) liftSource.Pause();
        }
        else
            WorldLoop(ref liftSource, library.stoneLiftMove, moving ? Audibility(view, lift.SoundPosition) * library.liftGain : 0f);

        var player = host && host.Scene ? host.Scene.player : null;
        float sleepGain = 0f;
        if (player && princess && princess.IsSleeping && !MillBattle.PlayingExteriorShot)
        {
            float distance = Vector2.Distance(player.transform.position, princess.transform.position);
            float rangeGain = Mathf.InverseLerp(23f, 12f, distance);
            sleepGain = rangeGain * rangeGain;
        }
        WorldLoop(ref sleepSource, library.princessSnoreLoop, sleepGain * library.snoreGain);
    }

    private static float Audibility(Camera view, Vector3 position)
    {
        if (!view) return 0f;
        Vector3 p = view.WorldToViewportPoint(position);
        if (p.z <= 0f) return 0f;
        float edge = Mathf.Max(Mathf.Abs(p.x - .5f), Mathf.Abs(p.y - .5f));
        return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.46f, .62f, edge));
    }

    private void WorldLoop(ref AudioSource source, AudioClip clip, float gain)
    {
        if (!clip || gain <= 0f)
        {
            if (source && source.clip) { source.Stop(); source.clip = null; }
            return;
        }
        if (!source) source = EnsureSource(null, true);
        source.volume = SfxVolume * gain;
        if (source.clip != clip)
        {
            source.clip = clip;
            source.Play();
        }
        else if (!source.isPlaying) source.UnPause();
    }

    private void StopAmbience()
    {
        WorldLoop(ref liftSource, null, 0f);
        WorldLoop(ref sleepSource, null, 0f);
    }

    private void UpdateEndingMusic(bool ending)
    {
        // Use the story position so restoring a slide also restores its music.
        if (endingTrack == ending && musicEnvelope >= 1f) return;
        musicEnvelope = Mathf.MoveTowards(musicEnvelope, endingTrack == ending ? 1f : 0f,
            Time.unscaledDeltaTime / .4f);
        musicSource.volume = MusicVolume * MusicGain * musicEnvelope;
        if (endingTrack == ending || musicEnvelope > 0f) return;
        endingTrack = ending;
        PlayMusic(ending ? library.endingMusic : GameplayTrack);
    }
}
