# libMotionCapByCamToAvatar

[日本語](README.ja.md) · **[First steps](docs/first-steps.md)** · [はじめての PoseLab](docs/first-steps.ja.md)

Experimental single-camera motion capture for Unity Humanoid avatars using MediaPipe Pose. All you need for the demo is a webcam and the Unity Editor.

**Drive an avatar live in PoseLab.** Switch between Standard, SD and SuperSD, or record a movement and compare the same frame on all three rigs.

![A standard avatar and a short-limbed SD avatar performing the same punches and front kicks](docs/images/poselab.gif)

*One webcam recording, two avatars. Standard on the left, SD on the right. The camera is 45° from the starting pose. The last 0.4 seconds blend back to the start for looping.*

## Try it

1. Clone this repository. In Unity Hub, open the root folder with Unity **6000.0.80f1**.
2. Open [PoseLab.unity](Assets/Scenes/PoseLab.unity), enter Play mode and allow camera access.
3. When you see **Tracking**, click **Avatar: Off** at the top right. Stand with your arms down, then move and watch the front and side views.
4. Click **Avatar: Standard** to try SD, then click again for SuperSD. Recording is optional. Use **Record** and **Stop recording** to save a clip for **Replay → Compare IK → Full Body**.

[Follow the first steps guide](docs/first-steps.md) for camera setup, troubleshooting and a short experiment with depth. The project includes MediaPipe, both pose models and the generated avatars.

“Recording A”, “Recording B” and similar labels refer to private development recordings. The original footage and per-frame pose data are not publicly available. To try playback, record a clip of your own in PoseLab.

For side steps, switch **Root: InPlace** to **Horizontal** and leave **Foot Lock** on. The [illustrated Japanese guide](PoseLab_Guide.html) includes interactive diagrams of the root motion modes. Open the local HTML file in a browser after cloning.

To preview the phone layout, select **Pose Lab** in the Hierarchy and set **Layout → Mobile** in the Inspector. Try portrait and landscape in the Game view. Both keep the front and side views visible.

If your phone starts with the rear camera, tap **Settings → Next camera** in the live view before recording to switch to the front camera.

### Use your own avatar

The [camera-to-Humanoid example](Assets/libMotionCap/README.md#カメラから-humanoid-を動かす) uses the reusable `Assets/libMotionCap` folder. Assign an Animator with a valid Humanoid Avatar. Interaction with an existing Animator Controller is untested. For pose data alone, read the `HumanPose` from `MotionSolver`.

To check avatar output and tracking recovery without a camera, exit Play mode and run **Tools → PoseLab → Check Motion API**. This check uses synthetic landmarks.

### Try it on a phone

The project targets **Android 10 or later on ARM64** and **iOS 16 or later**. The Android application ID is `jp.usapyonsoft.poselab`. Choose your own ID before distributing your app.

### Signing for an iPhone

PoseLab targets physical devices running iOS 16 or later. The shared bundle ID `com.example.poselab` is a placeholder. Before exporting from Unity on your Mac, create `UserSettings/PoseLabSigning.json` under the project root (ignored by Git). Replace the example values with your own IDs.

```json
{
  "bundleId": "org.yourdomain.poselab",
  "teamId": "ABCDE12345"
}
```

The [post-build script](Assets/Editor/PoseLabIosSigning.cs) changes only the exported Xcode project. Supplying `teamId` enables automatic signing. Omit it to select a team in Xcode under **Signing & Capabilities**. You can also skip the file and set both the bundle identifier and team in Xcode. After changing or removing the file, export to a fresh directory.

## What the project explores

A hand near the shoulder in an image could be resting there or reaching toward the camera. PoseLab lets you inspect the same movement from the front and side, compare image-only estimates with depth-assisted ones, and see how bone lengths and recent motion influence the result. Depth reversals, jitter and sliding feet are still possible.

| Path | Purpose |
| --- | --- |
| [Assets/libMotionCap](Assets/libMotionCap/README.md) | Camera input, model and backend switching, pose estimation, interpolation, tracking events, Humanoid output and third-party dependencies. |
| [Assets/Scenes](Assets/Scenes) | PoseLab scene, recording, experimental comparison pipeline and avatar preview. Start here to see how the components work together. |
| [How a 100° knee bend became 3°](docs/lessons-learned.md) | How we isolated a knee tracking error with synthetic data and what we learned about depth and visibility. |
| [Design notes](Assets/libMotionCap/DESIGN.md) · [Issue log](ISSUES.md) | Implementation details, experiments and limitations in Japanese. |

Live tracking starts with **Full on GPU** on Android and iOS devices and **Full on CPU** in the Editor and uses no lookahead. Open **Inference settings** (mobile: **Settings → Inference settings**), select **Lite**, then choose **Apply**. Replay provides additional comparisons. For mobile integration, see the [platform notes](Assets/libMotionCap/README.md).

## Inference performance on phones

These short PoseLab runs on December 30, 2026 used the Standard avatar, 640×480 input, a 30 fps camera request, Pixels rotation, and no recording. Inference time measures one input. Inference FPS counts inputs processed per second while the app also captures video and renders the avatar.

| Device | Model | CPU time | CPU inference FPS | GPU time | GPU inference FPS |
|---|---|---:|---:|---:|---:|
| Xperia SO-41A | Full | 142 ms | 5.7 | 83 ms | 9.6 |
| Xperia SO-41A | Lite | 99 ms | 7.5 | 68 ms | 11.0 |
| iPhone SE (2nd generation, iOS 18.6.2) | Full | 21–22 ms | 30 | ~14 ms | ~30 |

**Full on GPU — first inference and steady-state performance**

| Measurement | Xperia SO-41A | iPhone SE (2nd generation) |
|---|---:|---:|
| Tracker initialization + first inference | 3,082 ms | 223 ms |
| Steady-state inference per input | 83 ms | 14 ms |

The Xperia took about 3 seconds to initialize the tracker and complete the first inference when switching Full from CPU to GPU. Switching from Full to Lite on GPU took 1,779 ms on the same device.

**Heat on the iPhone SE** — The phone quickly felt very hot during CPU inference. Near the end of a 30-second recording, CPU inference took 28.54 ms per input (27.46 fps). One interval after recording stopped reached 32.53 ms. We did not measure device temperature or establish whether heat caused the slowdown.

While recording with Full on GPU, the Xperia averaged about 7.5 fps and the iPhone SE about 29 fps. The iPhone briefly dipped to 21.5 fps before returning to 30 fps. Sustained performance over longer sessions remains untested.

## Recordings and licensing

The Editor saves video and pose data under `PoseLabRecordings/`. Git ignores that directory and `PoseCompare/`. Leave both out of shared project archives.

Android ZIP exports in Downloads include camera footage. On iOS, the Files app can view and edit the app’s entire Documents folder. When reporting an issue, start with your device, settings and steps to reproduce it. Keep recordings of people and private spaces, signing settings and logs containing personal information out of public reports.

The original libMotionCap and PoseLab code, including the avatar generator, and accompanying documentation are available under the [MIT License](LICENSE).

Third-party materials retain their own terms. See the [MediaPipeUnityPlugin license](Assets/libMotionCap/ThirdParty/MediaPipe/LICENSE.md), [third-party notices](Assets/libMotionCap/ThirdParty/MediaPipe/Third%20Party%20Notices.md), [Full and Lite model licenses and sources](Assets/libMotionCap/ThirdParty/MediaPipe/MODELS.md) (Apache 2.0) and [MakeHuman measurement credits](Assets/libMotionCap/ThirdParty/MakeHuman/NOTICE.md) (CC0 1.0).
