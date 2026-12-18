using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SturgeonGame.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SturgeonGame.EditorTools
{
    /// <summary>메뉴 Sturgeon: 폴더 일괄 검증(CSV). 검증 씬이 없을 때 다시 만들기.</summary>
    public static class SturgeonMenu
    {
        public const string ScenePath = "Assets/SturgeonGame/Scenes/SturgeonValidation.unity";

        /// <summary>검증 씬이 없을 때 다시 만든다(맵 배치 툴의 "게임에서 해 보기"가 부른다). 씬은 저장소에 들어 있다.</summary>
        public static void CreateScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 8.5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = TileArt.Background;
            cameraObject.transform.position = new Vector3(16, 8.5f, -10);
            new GameObject("Sturgeon Game").AddComponent<GameController>();

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            var scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            Debug.Log($"검증 씬이 없어서 다시 만들었습니다: {ScenePath}");
        }

        [MenuItem("Sturgeon/폴더 일괄 검증…", priority = 20)]
        public static void ValidateFolderMenu()
        {
            string start = Path.Combine(Application.streamingAssetsPath, "SturgeonMaps");
            string folder = EditorUtility.OpenFolderPanel("검증할 맵 폴더 (.json, .lvl)", Directory.Exists(start) ? start : Application.dataPath, "");
            if (string.IsNullOrEmpty(folder)) return;
            string output = ValidateFolder(folder, Path.Combine(RunLog.Folder, $"validation-{DateTime.Now:yyyyMMdd-HHmmss}.csv"), 0.15, 100, true);
            if (output != null) EditorUtility.RevealInFinder(output);
        }

        /// <summary>명령줄: Unity.exe -batchmode -quit -projectPath &lt;Mario&gt; -executeMethod SturgeonGame.EditorTools.SturgeonMenu.ValidateFromCommandLine
        /// -sturgeonMaps &lt;폴더&gt; [-sturgeonOut &lt;csv&gt;] [-sturgeonNoise 0.15] [-sturgeonTrials 100]</summary>
        public static void ValidateFromCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string name, string fallback)
            {
                int i = Array.IndexOf(args, name);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
            }
            string folder = Arg("-sturgeonMaps", null);
            if (folder == null) { Debug.LogError("-sturgeonMaps <폴더>가 필요합니다."); EditorApplication.Exit(2); return; }
            string output = Arg("-sturgeonOut", Path.Combine(folder, "validation.csv"));
            double noise = double.Parse(Arg("-sturgeonNoise", "0.15"), CultureInfo.InvariantCulture);
            int trials = int.Parse(Arg("-sturgeonTrials", "100"), CultureInfo.InvariantCulture);
            string written = ValidateFolder(folder, output, noise, trials, false);
            EditorApplication.Exit(written == null ? 1 : 0);
        }

        static readonly string[] PictureHeader = { "picture_reference", "picture_same_share", "picture_diff_cells", "picture_max_diff" };

        /// <summary>폴더의 모든 맵을 분석해 CSV 한 줄씩 쓴다. 맵과 이름이 같은 .png(웹 "이미지 저장")가 있으면 그림 일치도 잰다.</summary>
        public static string ValidateFolder(string folder, string output, double noise, int trials, bool showProgress)
        {
            var files = Directory.GetFiles(folder)
                .Where(path => path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".lvl", StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
            if (files.Count == 0) { Debug.LogWarning($"{folder}에 .json/.lvl 맵이 없습니다."); return null; }
            var lines = new List<string> { Metrics.CsvLine(LevelReport.CsvHeader.Concat(PictureHeader).Append("error")) };
            int ok = 0;
            try
            {
                for (int i = 0; i < files.Count; i++)
                {
                    string name = Path.GetFileName(files[i]);
                    if (showProgress && EditorUtility.DisplayCancelableProgressBar("Sturgeon 일괄 검증", $"{name} ({i + 1}/{files.Count})", (float)i / files.Count))
                        break;
                    try
                    {
                        var level = Level.Load(File.ReadAllText(files[i]), name);
                        var report = Metrics.Analyze(level, noise, trials);
                        var row = Metrics.CsvRow(report, level).Concat(PictureColumns(level, files[i])).Append("");
                        lines.Add(Metrics.CsvLine(row));
                        ok++;
                    }
                    catch (Exception err)
                    {
                        var row = new[] { name }.Concat(Enumerable.Repeat("", LevelReport.CsvHeader.Length - 1 + PictureHeader.Length)).Append(err.Message);
                        lines.Add(Metrics.CsvLine(row));
                        Debug.LogError($"{name}: {err.Message}");
                    }
                }
            }
            finally
            {
                if (showProgress) EditorUtility.ClearProgressBar();
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
            File.WriteAllText(output, "\uFEFF" + string.Join("\n", lines) + "\n");   // BOM: 엑셀에서 한글이 깨지지 않게
            Debug.Log($"Sturgeon 일괄 검증: {ok}/{files.Count}개 맵 → {output}");
            return output;
        }

        static IEnumerable<string> PictureColumns(Level level, string mapFile)
        {
            string png = Path.ChangeExtension(mapFile, ".png");
            if (!level.HasPictures || !File.Exists(png)) return new[] { "", "", "", "" };
            Texture2D expected = null, composed = null;
            try
            {
                expected = PictureCheck.LoadPng(File.ReadAllBytes(png));
                composed = PictureCheck.Compose(level);
                var result = PictureCheck.Compare(expected, composed, level.TileSize);
                if (!result.SizeMatches) return new[] { Path.GetFileName(png), "size", "", "" };
                return new[]
                {
                    Path.GetFileName(png), result.SameShare.ToString("0.######", CultureInfo.InvariantCulture),
                    result.DiffCells.ToString(), result.MaxDiff.ToString(),
                };
            }
            finally
            {
                PictureCheck.Kill(expected);
                PictureCheck.Kill(composed);
            }
        }
    }
}
