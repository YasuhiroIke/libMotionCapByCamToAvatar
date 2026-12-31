# libMotionCap

[設計方針と開発目標](DESIGN.md) に、Humanoid の関節構成、キャリブレーションの流れ、検証項目をまとめている。

別の Unity プロジェクトに移植する場合は、 `Assets/libMotionCap` と隣の `Assets/libMotionCap.meta` を同じ位置にコピーする。フォルダ内の `.meta` もすべて保持する。テストシーン、テスト用アバター、プロジェクト設定はコピー対象に含めない。

| 場所 | 内容 |
| --- | --- |
| `Runtime/` | ライブラリ本体。独自の asmdef から使う場合は `LibMotionCap.Runtime` を参照する |
| `Resources/libMotionCap/` | Pose Landmarker の Full（`pose_landmarker_full.bytes`）と Lite（`pose_landmarker_lite.bytes`） |
| `ThirdParty/MediaPipe/` | MediaPipeUnityPlugin 0.16.3 のランタイム、ネイティブプラグイン、ライセンス |
| `ThirdParty/MakeHuman/` | [標準骨格比率の出典・権利者表記](ThirdParty/MakeHuman/NOTICE.md) と [CC0 1.0 原文](ThirdParty/MakeHuman/LICENSE.ASSETS.md) |

`LibMotionCap.StandardBodyProfile` は MakeHuman hm08 の関節間距離を身長比にした定数。移植時も上記の出典と原文を一緒に保持する。MakeHuman 本体のプログラム、メッシュ、リグは含まない。CC0 の対象は元アセット由来の数値で、ライブラリや他の依存物のライセンスは変更しない。

## カメラから Humanoid を動かす

下の例はカメラの使用許可を取得済みのシーンで使う。スクリプトを `CameraAvatar.cs` に保存し、Inspector の **Target Humanoid Animator** 欄に、有効な Humanoid Avatar が設定された `Animator` を割り当てる。Generic リグは非対応。Unity のメインスレッドで動かす。モデルを変更した場合は、新しい推論器が有効になった時点で推定履歴をリセットする。

```csharp
using LibMotionCap;
using UnityEngine;

public sealed class CameraAvatar : MonoBehaviour
{
    public Animator targetHumanoidAnimator;
    CameraFrames source;
    PoseSession session;
    MotionSolver solver;
    HumanoidDriver driver;
    static long Now => (long)(Time.realtimeSinceStartupAsDouble * 1000);

    void Start()
    {
        var cameraSettings = CameraSettings.Default;
        cameraSettings.Facing = CameraFacing.Front;
        if (!Application.isMobilePlatform && WebCamTexture.devices.Length > 0)
            cameraSettings.DeviceName = WebCamTexture.devices[0].name;
        source = CameraFrames.Open(cameraSettings);
        var backend = Application.isMobilePlatform ? PoseBackend.GPU : PoseBackend.CPU;
        session = new PoseSession(new InferenceSettings(PoseModelVariant.Full, backend),
            allowCpuFallback: true);
        solver = new MotionSolver(MotionSettings.Default);
        driver = new HumanoidDriver(targetHumanoidAnimator);
    }

    void Update()
    {
        if (driver == null) return;
        if (source.TryRead(out VideoFrame video))
        {
            var old = session.Active;
            session.Detect(video);
            if (old != null && old != session.Active) solver.Reset();
            solver.Push(session.LastFrame); // 未検出も渡す
        }
        else solver.Tick(Now);
    }

    void LateUpdate() => driver?.Apply(solver, Now);

    void OnDestroy()
    {
        driver?.Dispose();
        solver?.Dispose();
        session?.Dispose();
        source?.Dispose();
    }
}
```

### 既存の Animator Controller と併用する場合

有効な Humanoid Avatar が設定されていれば、アバターに付いている `Animator` をそのまま指定できる。**Editor の自動テストで確認したのは、Controller を設定していない生成リグへの姿勢適用まで。** 既存の Controller でアニメーションを再生しながらの動作は未検証。

上の例では `LateUpdate` で `HumanoidDriver.Apply(solver, Now)` を呼ぶ。Driver は Controller を停止・差し替えせず、適用できる姿勢があるときに `HumanPoseHandler.SetHumanPose` で書き込む。既存のアニメーションとのブレンドは行わない。

| 未検証の条件 | 現在の実装から予想される挙動 |
|---|---|
| Controller が同じ関節を動かす | Controller が先に姿勢を書き込む場合、追跡中や姿勢の保持中はキャプチャー側の姿勢が優先される。後から別のスクリプトや IK が書き込むと、結果が変わり得る。 |
| 指、目、顎などをアニメーションで動かす | 追跡対象外でも、Humanoid の筋肉値に含まれる動きは上書きされる可能性がある。表情やまばたきを BlendShape で動かす構成も未検証。Driver は BlendShape の値を直接変更しない。 |
| 追跡を失う・再捕捉する | 保持が終わり `Apply` が false を返すと、そのフレームは姿勢を書き込まない。Controller が更新を続けていれば、その時点のアニメーションが見える可能性がある。待機状態への自動遷移はなく、喪失時や再捕捉時に姿勢が急に切り替わることがある。 |
| Animator の Apply Root Motion を有効にする | アニメーションによる親オブジェクトの移動に、Driver の腰の移動や接地補正が重なり、移動量が大きくなったり足が滑ったりする可能性がある。Driver の `ApplyRootMotion` は Animator 側の設定を変更しない。 |

### 入力、描画、送信の周期を分ける

- `Push` は入力ごとに1回。正立後の画像寸法と単調増加するミリ秒時刻を使う。動画の場合は `Tick` と `Evaluate` にも同じ再生時計を使い、巻き戻しや人物の変更時には `Reset()` する。`ResetCalibration()` は直立基準だけを取り直す。
- `session.LastFrame` は次の推論まで借りられる。外部入力は `PoseFrame` に MediaPipe 順の33点（ImagePoints、WorldPoints、Visibility、任意の Presence）を入れる。検出できないときは時刻と `Detected=false` を渡す。画像のないフレームでは `Tick` だけ呼ぶ。
- `MotionPose pose = default;` を送信先ごとに保持する。`solver.TryGetPose(ref pose)` は最新値、`solver.Evaluate(nowMs, ref pose)` は時刻に応じた筋肉値とルート変位を返す。false のときは送信を見送る。配列は再利用されるので非同期送信・保存時はコピーする。`driver.Apply(pose)` で受信した姿勢を適用できる。
- ローカル描画の `driver.Apply(solver, nowMs)` は、PoseLab と同じく受け側の関節回転を補間する。筋肉値の補間とは結果が異なる場合がある。false のときに表示を隠すか、待機アニメーションに戻すかはアプリで決める。

### 姿勢、補間、追跡状態

設定は `MotionSettings.Default` から変更する。既定は MakeHuman、XYWithZ、Rest、Stance と平滑化が有効、平行投影、InPlace。透視投影は `Perspective=true` と `Camera=new PoseCamera(50,10)` のように指定する。立位を仮定しない用途では `Stance=false` と `Neutral=NeutralMode.Off` を選べる。ライブでは先読みしないため、次の点を使ったジャンプ補正は行わない。

- 実行中に `solver.Smoothing`、`solver.Interpolation`（None / Quick / Smooth）、`solver.RootMotion` を変更できる。補間は直前の姿勢から最新値へ近づける方式。入力間隔が230 msを超えると補間を止める。
- `solver.StateChanged` で状態変更を受け取れる。`solver.Tracking` は初期化・探索・追跡・保持・喪失・復帰の状態、最終検出と採用の時刻、直立基準や原点の準備状況を返す。Tracking は人物の同一性を保証しない。`Quality.PoseHeld` は肩幅などの異常で姿勢を保持した場合に立つ。
- ライブラリは未検出時に直前の姿勢を最大150 ms保持し、入力停止が500 msを超えると喪失扱いにする。PoseLab は従来の表示に合わせて `HoldMissingMs=0`、`LostAfterMs=2000`。どちらも肩幅異常時の保持は別に働く。
- `HumanoidDriverSettings.Default` から接地固定、床合わせ、ルート移動、位置の書き込みを個別に変更できる。直立したリグで生成し、身長は必要なら `AvatarHeight` で指定する。0 は脚長から自動推定。`FloorHeight` はアバター原点に対する高さ。`MotionPose.RootOffset` は身長単位で、プレビューの向きに合わせて画像右を −X に変換済み。足の接地補正は受け側で行う。

このリポジトリの Editor では、再生を停止して **Tools → PoseLab → Check Motion API** を実行すると、カメラや録画なしで合成座標による追跡・復帰・アバター適用を確認できる。

## 腰の移動を取得する

固定カメラの映像ごとに [HipMotion](Runtime/HipMotion.cs) を1つ持ち、人物を検出した入力ごとに `Update(image, width, height, ms, camera)` を呼びます。入力は正規化した画像座標33点と画像サイズ、ミリ秒の時刻、`PoseCamera` です。両足首まで映して直立し、`Ready` が true になると、取得した原点からの腰の変位を身長単位で受け取れます。

`HipMotion.Select(offset, mode)` で `RootMotionMode` の InPlace（ゼロ）、Horizontal（X）、GroundPlane（XZ）、Full（XYZ）を選べます。画像右が +X、上が +Y、カメラ側が +Z です。World 座標の Z と向きが逆です。アバターの身長と表示軸に合わせて変換し、関節回転とは別に適用します。カメラや人物の切り替え時は `Reset()` で原点を取り直します。

足が見切れる場合の実験モード `TorsoX` は [TorsoMotion](Runtime/TorsoMotion.cs) を使います。`Update(image, visibility, width, height, ms)` の戻り値は左右の変位（身長単位）です。カメラとの距離を保ち、顔・両肩・両腰を映して約0.5秒直立してください。開始時の胴長で縮尺を固定します。腰の下には画面高の15%以上の余白を残します。アプリ側で `Ready` を確認し、人物やカメラが変わったら `Reset()` します。`HipMotion.Select` は移動軸の選択だけを行います。

## 推論設定

`LibMotionCap.InferenceSettings` でモデル（Full / Lite）と推論先（CPU / GPU）を指定する。既定値は Full / CPU。カメラと独立しているので、録画の再推論にも同じ設定を使える。

```csharp
var settings = new InferenceSettings(PoseModelVariant.Lite, PoseBackend.CPU);
tracker = new PoseTracker(settings);
```

映像の開始時に一度生成し、各フレームで `tracker.Detect(...)` を呼ぶ。終了時に `tracker.Dispose()` で解放する。設定は生成時にコピーされ、後から変数を書き換えても動作中の推論器には影響しない。`tracker.Settings` で使用中の設定を取得できる。従来の `new PoseTracker()` やモデル・推論先を直接渡す形式も使える。

### 動的切り替えと CPU フォールバック

動的に切り替える場合は、単体の `PoseTracker` の代わりに `PoseSession` を映像ごとに保持する。PoseLab は Android／iOS 実機で Full／GPU、Editor で Full／CPU から開始する。

```csharp
// 映像開始時
var session = new PoseSession(
    new InferenceSettings(PoseModelVariant.Full, PoseBackend.GPU),
    allowCpuFallback: true);

// 毎フレーム。画像を取得できたときだけ呼ぶ。
if (source.TryRead(out var frame, out long ms) &&
    session.Detect(frame, ms, source.FrameRotation))
{
    var points = session.Active.ImagePoints; // 次の Detect までに使う
}

// 設定変更時だけ呼ぶ。次の Detect で同じカメラ画像を使って切り替える。
session.Request(new InferenceSettings(PoseModelVariant.Lite, PoseBackend.GPU));

// 映像終了時
session.Dispose();
```

- `Pending` は変更予約、`Requested` は適用した要求、`Active.Settings` は動作中の推論器の設定。初回推論までは `Active` が null。推論器の破棄はセッションが行う。
- 初期化と初回推論は同期処理。人物が映らず `Detect` が false でも切り替えは完了する。切り替えに失敗した場合は `SwitchError` に例外が入り、元の推論器で処理を続ける。使用できる推論器がなければ例外が呼び出し側に届く。
- `allowCpuFallback` は既定で false。true なら GPU の初期化・初回推論・追跡中の例外時に同一モデルの CPU で同じ画像を再試行する。`GpuError` と `SwitchError` は直近の推論分だけ有効。`UsingFallback` が true の間も GPU の自動再試行は行わない。再試行するには `session.Request(session.Requested)` を一度呼ぶ。

## カメラの向きと要求サイズ

`CameraSettings.Default` は前面、640×480、30 FPS、Pixels。サイズと FPS の 0 は端末任せ。`DeviceName` を指定すると向きより名前を優先する。`source.Info` でセンサーの実寸法、回転、上下反転、正立後の寸法を確認できる。`CameraRotationMode.Points` では画像の回転が残るため、推論には `VideoFrame` ごと渡す。プレビューの回転と左右ミラーは表示側で扱う。

スマホではアプリ側でカメラ権限を取得してから、前面は `CameraFacing.Front`、背面は `CameraFacing.Back` を指定する。Unity が列挙した中で最初に向きが一致するカメラを開き、名前は `source.DeviceName` で確認できる。該当するカメラがないときは `InvalidOperationException` を返す。特定のレンズや外付けカメラを選ぶ場合はデバイス名を指定する。

```csharp
CameraFrames source;

// 権限取得後に一度だけ開く。preview と tracker はアプリで用意する。
void StartCamera() => source = CameraFrames.Open(CameraFacing.Front);

// Update 内で1回だけ読み、プレビューと推論で同じ画像を使う。
void Update()
{
    if (source == null || !source.TryRead(out var frame, out long ms)) return;
    preview.texture = frame; // UnityEngine.UI.RawImage
    preview.uvRect = new Rect(0, 1, 1, -1);
    tracker.Detect(frame, ms, source.FrameRotation);
}

// 撮影終了時に呼ぶ。
void OnDestroy() => source?.Dispose();
```

`frame` は先頭行が画像の上端の RGBA32 テクスチャ。上の例では表示時に上下を合わせる。自撮り用の左右反転は表示側で行う。テクスチャは次の取得で再利用されるため、録画や非同期処理で後から参照する場合はその場で画素をコピーする。アプリ側で破棄しない。

`new CameraFrames(device)` は従来どおり 640×480・30 fps を要求し、正立画像を返す。サイズを指定する場合は `new CameraFrames(device, width, height, fps)` を使う。要求と実際の出力は一致するとは限らない。取得後に `SensorWidth`、`SensorHeight`、`Rotation` を参照する。

実験用の `rotatePixels: false` では、`tracker.Detect(frame, ms, source.FrameRotation)` で画像と World の座標を正立に戻す。推論には回転前の画像が渡るため、追跡結果は通常と異なる場合がある。90度・270度では正立画像の幅と高さを入れ替えて後段に渡す。

## ライセンス

自作コードと自作文書は [MIT ライセンス](LICENSE.md) です。ライブラリの全部または重要な部分を再配布するときは、著作権表示と許諾文を含めてください。

- MediaPipeUnityPlugin には[独自の MIT 表記](ThirdParty/MediaPipe/LICENSE.md)と[第三者の権利表記](ThirdParty/MediaPipe/Third%20Party%20Notices.md)があります。
- Pose Landmarker の Full と Lite は [Apache 2.0](ThirdParty/MediaPipe/LICENSE-APACHE-2.0.txt) です。[配布元・照合結果](ThirdParty/MediaPipe/MODELS.md)も同梱しています。
- アプリ配布時は、配布するコンポーネントに必要なライセンス原文と権利表記をアプリ内のライセンス画面や同梱文書などで提供してください。Unity プロジェクトに置いた文書がビルドに含まれるかは別途確認が必要です。

## 組み込み時の確認

- Unity 6000.0.80f1 で開発。移植先では uGUI が必要。MediaPipe は同梱しているので、同じプラグインを Package Manager などで二重に導入しない。
- Android は ARM64 用。PoseLab プロジェクトの最低対応 OS は Android 10（API レベル 29）。最終 APK の `lib/arm64-v8a/` に互換性のある `libc++_shared.so` が1つ入ることを確認する。このフォルダには同梱していない。
- iOS は実機用 ARM64。カメラを使う場合はホスト側でカメラ使用目的と権限要求を設定する。
  - PoseLab の[ビルド設定例](../Editor/PoseLabIosCameraUsage.cs)は、生成された Xcode プロジェクトの `Info.plist` で `NSCameraUsageDescription` が未設定または空の場合だけ、日本語の説明を追加する。Player Settings の Camera Usage Description に設定した文言は優先される。
  - PoseLab では `UIFileSharingEnabled` と `LSSupportsOpeningDocumentsInPlace` を毎回 YES に設定する。録画停止後、iOS の「ファイル」→「この iPhone 内」→ アプリ名 → `PoseLabRecordings` から日時ごとのフォルダをコピーできる。**アプリの Documents 全体が閲覧・編集の対象になる**ため、組み込み先では共有の要否を確認する。
  - この例は `Assets/libMotionCap` の外にある。組み込み先では実際の用途に合わせて説明を用意し、カメラを開く前に権限を要求する。実行時の例は [PoseLab.Open](../Scenes/PoseLab.cs) を参照。
- 推論先の既定値は CPU。`PoseTracker` 単体の `Backend` は指定した Delegate を返す。GPU 例外時の CPU 再試行には `PoseSession` を使う。
- `new PoseTracker()` は Full、`new PoseTracker(PoseModelVariant.Lite)` は Lite を使う。`Model` で選択を確認できる。PoseLab はカメラを維持し、新しいトラッカーの初回推論が成功してから古い方を Dispose する。切り替え中は両モデルのメモリが必要になる。
- MediaPipe 更新時は、Editor 用の `LocalResourceManager.cs` のモデル参照先を `Assets/libMotionCap/Resources/libMotionCap` に合わせる。
