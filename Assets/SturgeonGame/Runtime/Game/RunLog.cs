using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SturgeonGame.Core;
using UnityEngine;

namespace SturgeonGame
{
    /// <summary>플레이 결과 기록. 에디터에서는 프로젝트 폴더의 ValidationResults/, 빌드에서는 persistentDataPath/ValidationResults/.</summary>
    public static class RunLog
    {
        public static string Folder
        {
            get
            {
                string root = Application.isEditor ? Path.GetFullPath(Path.Combine(Application.dataPath, "..")) : Application.persistentDataPath;
                string folder = Path.Combine(root, "ValidationResults");
                Directory.CreateDirectory(folder);
                return folder;
            }
        }

        /// <summary>한 판을 plays.jsonl에 한 줄로 덧붙인다.</summary>
        public static string Append(Level level, PlayerSim sim, string player, bool enemiesHurt, float seconds, RunResult bot = null)
        {
            var record = new Dictionary<string, object>
            {
                ["time"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"),
                ["map"] = level.Name,
                ["seed"] = level.Seed,
                ["difficulty"] = level.Difficulty,
                ["params"] = level.Params,
                ["player"] = player,
                ["enemiesHurt"] = enemiesHurt,
                ["cleared"] = sim.Phase == Phase.Clear,
                ["reason"] = sim.Reason.ToString(),
                ["end"] = new[] { sim.Pos.R, sim.Pos.C },
                ["seconds"] = Math.Round(seconds, 2),
                ["ticks"] = sim.Ticks,
                ["moves"] = sim.MoveLog.Count,
                ["jumps"] = sim.Jumps,
                ["coins"] = sim.Coins,
                ["stomps"] = sim.Stomps,
                ["itemHits"] = sim.ItemHits,
                ["ruleViolations"] = sim.RuleViolations,
                ["mistakes"] = bot?.Mistakes,
                ["trail"] = sim.Trail.Select(cell => new[] { cell.R, cell.C }).ToList(),
            };
            return Write(record);
        }

        /// <summary>Mario AI 물리 조작으로 한 판.</summary>
        public static string AppendArcade(Level level, ArcadeSim sim, bool enemiesHurt, float seconds)
        {
            var end = sim.PlayerCell;
            var record = new Dictionary<string, object>
            {
                ["time"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"),
                ["map"] = level.Name,
                ["seed"] = level.Seed,
                ["difficulty"] = level.Difficulty,
                ["params"] = level.Params,
                ["player"] = "human:arcade",
                ["enemiesHurt"] = enemiesHurt,
                ["cleared"] = sim.Phase == Phase.Clear,
                ["reason"] = sim.Reason.ToString(),
                ["end"] = new[] { end.R, end.C },
                ["seconds"] = Math.Round(seconds, 2),
                ["ticks"] = sim.Ticks,
                ["jumps"] = sim.Jumps,
                ["coins"] = sim.Coins,
                ["stomps"] = sim.Stomps,
                ["itemHits"] = sim.ItemHits,
                ["trail"] = sim.Trail.Select(cell => new[] { cell.R, cell.C }).ToList(),
            };
            return Write(record);
        }

        static string Write(Dictionary<string, object> record)
        {
            string path = Path.Combine(Folder, "plays.jsonl");
            File.AppendAllText(path, MiniJson.Serialize(record) + "\n");
            return path;
        }
    }
}
