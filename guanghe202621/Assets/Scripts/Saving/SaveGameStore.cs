using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace GameSaving
{
    /// <summary>固定四个槽：0 自动，1—3 手动。临时写入、原子替换、校验和及上一版备份。</summary>
    public sealed class SaveGameStore
    {
        [Serializable] private sealed class Envelope { public string signature = "DQ_STORY_SAVE"; public string checksum; public string payload; }
        public const int SlotCount = 4;
        public string DirectoryPath { get; }
        public SaveGameStore(string directoryPath) { DirectoryPath = directoryPath; }
        public string GetPath(int slot)
        {
            if (slot < 0 || slot >= SlotCount) throw new ArgumentOutOfRangeException(nameof(slot));
            return Path.Combine(DirectoryPath, slot == 0 ? "auto.json" : "story_" + slot + ".json");
        }

        public SaveSlotInfo Read(int slot)
        {
            string file = GetPath(slot);
            var result = new SaveSlotInfo { Slot = slot, Exists = File.Exists(file) || File.Exists(file + ".bak") };
            if (!result.Exists) return result;
            if (TryRead(file, out var data, out var error)) { result.IsValid = true; result.Data = data; return result; }
            if (TryRead(file + ".bak", out data, out _))
            { result.IsValid = true; result.Data = data; result.RecoveredBackup = true; return result; }
            result.Error = "存档无法读取：" + error;
            return result;
        }

        private static bool TryRead(string file, out SaveGameData data, out string error)
        {
            data = null; error = "文件不存在";
            try
            {
                if (!File.Exists(file)) return false;
                var envelope = JsonUtility.FromJson<Envelope>(File.ReadAllText(file, Encoding.UTF8));
                if (envelope == null || envelope.signature != "DQ_STORY_SAVE" || string.IsNullOrEmpty(envelope.payload) ||
                    envelope.checksum != Checksum(envelope.payload)) throw new InvalidDataException("文件校验失败");
                data = JsonUtility.FromJson<SaveGameData>(envelope.payload);
                if (data == null || data.version != 1 || string.IsNullOrEmpty(data.scenePath) ||
                    !data.scenePath.StartsWith("Assets/", StringComparison.Ordinal) || !data.scenePath.EndsWith(".unity", StringComparison.Ordinal) ||
                    data.scenePath.Contains("..") || data.player == null || data.presentation == null || data.presentation.story == null ||
                    data.world == null || data.tapes == null || data.quests == null || data.playSeconds < 0 ||
                    double.IsNaN(data.playSeconds) || double.IsInfinity(data.playSeconds) || data.chapter < 1 || data.chapter > 3 ||
                    !Finite(data.player.position.x) || !Finite(data.player.position.y)) throw new InvalidDataException("版本或内容不受支持");
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is UnauthorizedAccessException || exception is ArgumentException)
            { data = null; error = exception.Message; return false; }
        }

        public void Write(int slot, SaveGameData data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            string file = GetPath(slot), temporary = file + ".tmp";
            Directory.CreateDirectory(DirectoryPath);
            string payload = JsonUtility.ToJson(data);
            string json = JsonUtility.ToJson(new Envelope { payload = payload, checksum = Checksum(payload) }, true);
            try
            {
                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                { writer.Write(json); writer.Flush(); stream.Flush(true); }
                // 主文件有效才轮换备份，避免把损坏的主文件覆盖到尚可用的备份上。
                if (File.Exists(file)) File.Replace(temporary, file, TryRead(file, out _, out _) ? file + ".bak" : null);
                else File.Move(temporary, file);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private static bool Finite(float n) => !float.IsNaN(n) && !float.IsInfinity(n);
        private static string Checksum(string value)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", string.Empty);
        }
    }
}
