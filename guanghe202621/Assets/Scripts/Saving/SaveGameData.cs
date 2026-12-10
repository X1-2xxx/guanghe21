using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameSaving
{
    /// <summary>只保存普通数据，不把场景对象、预制体或 Unity 实例引用写进文件。</summary>
    [Serializable]
    public sealed class SaveGameData
    {
        public int version = 1;
        public string scenePath;
        public string savedAtUtc;
        public double playSeconds;
        public int chapter = 1;
        public PlayerSaveData player = new PlayerSaveData();
        public PresentationSaveData presentation = new PresentationSaveData();
        public List<WorldObjectSaveData> world = new List<WorldObjectSaveData>();
        public List<TapeSaveData> tapes = new List<TapeSaveData>();
        public List<InnQuestSaveData> quests = new List<InnQuestSaveData>();
        public List<ParticipantSaveData> participants = new List<ParticipantSaveData>();
    }

    [Serializable] public sealed class PlayerSaveData
    {
        public Vector2 position, velocity, returnPosition;
        public int facing = 1;
        public bool running, jump, shoes, cardboard;
        public string checkpoint;
    }

    [Serializable] public sealed class WorldObjectSaveData
    {
        public string id;
        public bool active, hasBody;
        public Vector3 position, scale;
        public Quaternion rotation = Quaternion.identity;
        public Vector2 velocity;
        public Vector2 spawnPosition;
        public float spawnRotation;
        public float angularVelocity, gravity;
        public int bodyType, constraints;
        public bool simulated;
        public bool[] colliders, renderers;
    }

    [Serializable] public sealed class TapeSaveData
    {
        public string source, target, owner;
        public int sourceCollider, targetCollider;
        public Vector2 anchor, connectedAnchor;
        public float restAngle;
        public bool platform;
    }

    [Serializable] public sealed class InnQuestSaveData
    {
        public string id, episode;
        public int stage, collected;
        public bool rewardReleased, rewardFlying;
    }

    [Serializable] public sealed class StorySaveData
    {
        public List<string> completed = new List<string>(), scheduled = new List<string>();
        public List<string> pending = new List<string>(), received = new List<string>();
        public string episode, step;
        public bool resetOnly;
        public bool resetHintVisible;
        public string lastDialogueStep, lastDialogueLine;
        public int page;
    }

    [Serializable] public sealed class PresentationSaveData
    {
        public StorySaveData story = new StorySaveData();
        public string pendingCliffReply;
        public bool midstop, underfoot, runLock, resetUnlocked, stackLaunch, airStop;
        public bool runup, brokenWallOnce, runupHint;
        public bool began, forcedRun, villageSunk, openingReset, jumpAcquired, wallBroken, actorHeld;
        public bool pendingBridge, pendingJump, pendingDiscovery;
        public List<string> onceBarks = new List<string>();
    }

    public sealed class SaveSlotInfo
    {
        public int Slot { get; internal set; }
        public bool Exists { get; internal set; }
        public bool IsValid { get; internal set; }
        public bool RecoveredBackup { get; internal set; }
        public string Error { get; internal set; }
        public SaveGameData Data { get; internal set; }
        public string Title => "存档 " + (Slot + 1);
        public string Act => Data == null ? string.Empty : SaveGameText.Act(Data.chapter);
        public string Location => Data == null ? string.Empty : SaveGameText.Location(Data.chapter);
        public string Chapter => Data == null ? "尚未开始" : SaveGameText.Chapter(Data.chapter);
        public string PlayTime => Data == null ? "--:--:--" : SaveGameText.Duration(Data.playSeconds);
    }

    /// <summary>其他程序的机关可实现此接口，返回自己的 JSON；不需要依赖或查找存档 UI。</summary>
    public interface ISaveGameParticipant
    {
        string SaveKey { get; }
        string CaptureSaveState();
        void RestoreSaveState(string json);
    }
    [Serializable] public sealed class ParticipantSaveData { public string id, key, json; }

    public static class SaveGameText
    {
        public static string Act(int chapter) => chapter switch { 5 => "第五幕", 4 => "第四幕", 3 => "第三幕", 2 => "第二幕", _ => "第一幕" };
        public static string Location(int chapter) => chapter switch { 5 => "磨坊", 4 => "郊外后段", 3 => "旅馆", 2 => "郊外", _ => "村庄" };
        public static string Chapter(int chapter) => Act(chapter) + " " + Location(chapter);
        public static string Duration(double seconds)
        {
            long whole = (long)Math.Max(0, Math.Floor(seconds));
            // 一小时内显示“分、息”；达到一小时后改为“时、分”，省略秒数。
            return whole < 3600
                ? (whole / 60) + "分" + (whole % 60).ToString("00") + "息"
                : (whole / 3600) + "时" + (whole / 60 % 60).ToString("00") + "分";
        }
    }
}
