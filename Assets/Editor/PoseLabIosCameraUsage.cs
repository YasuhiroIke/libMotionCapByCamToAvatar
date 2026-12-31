#if UNITY_IOS
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;

// PoseLab 専用の設定例。組み込み先ではアプリの用途に合わせて変更する。
// PoseLab example only. Review the camera message and file sharing for your app.
internal static class PoseLabIosCameraUsage
{
    const string Key = "NSCameraUsageDescription";
    const string Description = "カメラで体の動きを読み取り、アバターを動かします。録画を選ぶと映像と姿勢データを端末に保存します。";

    // 生成された Xcode プロジェクトだけを編集し、既存の説明は優先する。
    // Edit only the generated plist and preserve any existing camera message.
    [PostProcessBuild(100)]
    internal static void OnPostprocessBuild(BuildTarget target, string outputPath)
    {
        if (target != BuildTarget.iOS) return;

        string path = Path.Combine(outputPath, "Info.plist");
        var plist = new PlistDocument();
        plist.ReadFromFile(path);
        if (!plist.root.values.TryGetValue(Key, out var value) ||
            string.IsNullOrWhiteSpace(value.AsString()))
        {
            plist.root.SetString(Key, Description);
        }

        // 「ファイル」から録画を取り出せるようにする。共有対象は Documents 全体。
        // Expose all of Documents in Files, including PoseLabRecordings.
        plist.root.SetBoolean("UIFileSharingEnabled", true);
        plist.root.SetBoolean("LSSupportsOpeningDocumentsInPlace", true);
        plist.WriteToFile(path);
    }
}
#endif
