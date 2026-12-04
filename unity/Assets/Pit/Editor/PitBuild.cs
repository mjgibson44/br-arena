// Makes the apps: a Mac one and a Windows one from the same project, from the menu or from the
// command line.
//
//   <Unity> -batchmode -quit -projectPath unity -executeMethod Pit.Editor.PitBuild.Mac
//   <Unity> -batchmode -quit -projectPath unity -executeMethod Pit.Editor.PitBuild.Windows
//
// They land in unity/Build/Mac/The Pit.app and unity/Build/Windows/The Pit.exe. See unity/README.md.

using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Pit.Editor
{
    public static class PitBuild
    {
        /// <summary>The one scene there is, with nothing in it: the game makes itself when the program starts (see PitApp).</summary>
        private const string ScenePath = "Assets/Pit/Boot.unity";

        [MenuItem("The Pit/Build for Mac")]
        public static void Mac()
        {
            Build(BuildTarget.StandaloneOSX, "Build/Mac/The Pit.app");
        }

        [MenuItem("The Pit/Build for Windows")]
        public static void Windows()
        {
            Build(BuildTarget.StandaloneWindows64, "Build/Windows/The Pit.exe");
        }

        /// <summary>To play it in the editor: an empty scene, rather than Unity's sample one with a camera and a lamp of its own.</summary>
        [MenuItem("The Pit/Open the empty scene")]
        public static void OpenScene()
        {
            EnsureScene();
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        /// <summary>The settings the game depends on, said here so that they cannot quietly drift.</summary>
        [MenuItem("The Pit/Apply project settings")]
        public static void Settings()
        {
            PlayerSettings.productName = "The Pit";
            PlayerSettings.companyName = "The Pit";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, "com.thepit.desktop");
            // Colours are worked out as they should look, and written as they are (as the web and Mac
            // versions do): nothing converts them on the way to the screen.
            PlayerSettings.colorSpace = ColorSpace.Gamma;
            PlayerSettings.macRetinaSupport = true;
            PlayerSettings.defaultIsNativeResolution = true;
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = false;
            PlayerSettings.SplashScreen.show = false;
            // (Mono: the Windows app can then be made on a Mac.)
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetApiCompatibilityLevel(NamedBuildTarget.Standalone, ApiCompatibilityLevel.NET_Standard);
            EnsureScene();
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
        }

        private static void EnsureScene()
        {
            if (File.Exists(ScenePath)) return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.Refresh();
        }

        private static void Build(BuildTarget target, string path)
        {
            Settings();
            string folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            var options = new BuildPlayerOptions();
            options.scenes = new[] { ScenePath };
            options.locationPathName = path;
            options.targetGroup = BuildTargetGroup.Standalone;
            options.target = target;
            options.options = BuildOptions.None;

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            if (summary.result == BuildResult.Succeeded)
            {
                Debug.Log("[the pit] built " + path + ": " + (summary.totalSize / (1024 * 1024)) + " MB in " + Math.Round(summary.totalTime.TotalSeconds) + " s");
                return;
            }
            Debug.LogError("[the pit] the build of " + path + " did not succeed: " + summary.result + ", " + summary.totalErrors + " errors");
            if (Application.isBatchMode) EditorApplication.Exit(1);
        }
    }
}
