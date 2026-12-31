#if UNITY_IOS
using System;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
using UnityEngine;

// PoseLab のローカル署名設定。共有する PlayerSettings は書き換えない。
// Apply local signing overrides only to the exported Xcode project.
internal static class PoseLabIosSigning
{
    const string SettingsPath = "UserSettings/PoseLabSigning.json";

    [Serializable]
    sealed class Settings
    {
        public string bundleId = "";
        public string teamId = "";
    }

    [PostProcessBuild(110)]
    internal static void OnPostprocessBuild(BuildTarget target, string outputPath)
    {
        if (target != BuildTarget.iOS || !File.Exists(SettingsPath)) return;
        Settings settings;
        try
        {
            settings = JsonUtility.FromJson<Settings>(File.ReadAllText(SettingsPath));
        }
        catch (ArgumentException)
        {
            throw new BuildFailedException($"Invalid JSON in {SettingsPath}.");
        }

        string bundle = settings?.bundleId?.Trim() ?? "";
        string team = settings?.teamId?.Trim() ?? "";
        if (!Regex.IsMatch(bundle, @"^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$") ||
            bundle.Equals("com.example.poselab", StringComparison.OrdinalIgnoreCase))
            throw new BuildFailedException($"Set a unique bundleId in {SettingsPath}.");
        if (team.Length != 0 && !Regex.IsMatch(team, "^[A-Z0-9]{10}$"))
            throw new BuildFailedException($"Use a 10-character Apple teamId in {SettingsPath} or omit it.");

        string path = PBXProject.GetPBXProjectPath(outputPath);
        var project = new PBXProject();
        project.ReadFromFile(path);
        string app = project.GetUnityMainTargetGuid();
        // アプリだけに固有 ID を設定し、Framework の ID は維持する。
        // Keep the framework's own identifier. An omitted team leaves signing to Xcode.
        project.SetBuildProperty(app, "PRODUCT_BUNDLE_IDENTIFIER", bundle);
        if (team.Length != 0)
        {
            foreach (string guid in new[] { app, project.GetUnityFrameworkTargetGuid() })
            {
                project.SetTeamId(guid, team);
                project.SetBuildProperty(guid, "DEVELOPMENT_TEAM", team);
                project.SetBuildProperty(guid, "CODE_SIGN_STYLE", "Automatic");
            }
        }
        project.WriteToFile(path);
    }
}
#endif
