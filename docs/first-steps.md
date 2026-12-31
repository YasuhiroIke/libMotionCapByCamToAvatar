# First steps with PoseLab

[Back to the README](../README.md) · [日本語](first-steps.ja.md)

**Your first experiment is to watch yourself reach toward the camera from a side view.** You need a webcam and the Unity Editor. PoseLab generates both avatars. You can start without a recording or a separate model download.

## 1. Open the scene

If you already have the project, use your existing copy. Otherwise, run this command in a terminal.

```sh
git clone https://github.com/YasuhiroIke/libMotionCapByCamToAvatar.git
```

1. In Unity Hub, add the folder containing `Assets`, `Packages` and `ProjectSettings`. Open it with Unity **6000.0.80f1** and let the initial import finish.
2. In the Project window, double-click **Assets → Scenes → PoseLab**.
3. Give the Game view a landscape layout. Click ▶ at the top of the Editor and grant camera access if prompted.

**Check the Game view.** You should see **POSE LAB** at the top left and a camera feed on the left. **No recordings** is expected on a fresh checkout.

### Try the phone layout

In the same scene, select **Pose Lab** in the Hierarchy and choose **Layout** in the Inspector. **Auto** uses Mobile on mobile platforms and Desktop elsewhere. To preview it in the Editor, choose **Mobile** and try 9:16 and 16:9 in the Game view. Sections 2 onward describe Desktop.

**Switch to the front camera**

PoseLab starts with the first camera Unity lists. If you see the rear camera view, tap **Settings** at the bottom right of the live view before recording, then **Next camera** at the bottom left of the panel. Repeat until you see yourself. If the button reads **Retry camera**, check the app’s camera permission and tap it to try again.

1. Mobile starts with the Standard avatar. The front and side panels sit below the camera in portrait and beside it in landscape. Stand briefly with your arms down and both ankles visible.
2. Open **Settings** to change the avatar, Root, Foot Lock, Smooth, Blend or Lens. Try **Root: Horizontal** for side steps. Tap **Done** to return or **Reset** to reacquire the origin and standing reference.
3. Tap **Record** for manual recording or **5s + 30s** for a five-second delay and a 30-second take. Both save camera footage including the background and raw detections. Tap **Cancel timer** during the delay or **Stop recording** during capture.
4. Open **Clips**, select a take with **Older / Newer**, then tap **Replay**. Tap **Play**, step with **−1 / +1**, or drag the timeline. Change sampling and lookahead under **Settings → Tracking settings**. Tap **Live** to return to the camera.

Mobile replay starts with Filtered, MakeHuman, Neutral: Rest, Stance ON and Lookahead OFF. It inherits Foot Lock from live view.

## 2. Check live tracking

Start with **Full**. Open **Inference settings** below the FPS counter or **Settings → Inference settings** on mobile. Choose **Full** or **Lite** and press **Apply**. **Active** shows the current settings and **Selected** previews your choices. **Cancel** discards changes. Switching is disabled while recording or counting down.

The preview may pause briefly. The time in ms covers initialization and the first inference. Switching resets pose history. Stand upright again and let FPS settle before comparing. In replay, **Recorded Full** or **Recorded Lite** identifies the original model. Older sessions show **Recorded**.

**Compare inference delegates**  On Android and iOS devices, choose **CPU** or **GPU** in **Inference settings**. Press **Apply** once to change both model and delegate. PoseLab starts with Full on GPU on Android and iOS devices. The Unity Editor starts with Full on CPU. Changing only the delegate keeps the camera open. PoseLab retries on CPU if GPU initialization or inference throws an exception. **Active** on screen and **Delegate** in logs and recordings identify the configured delegate. Some operations may still run on CPU. Keep the model and camera settings fixed and compare inference time and FPS in **PoseLab: Perf** after warm-up.

**Compare camera settings** under **Settings → Camera settings** on mobile or **Camera settings** above the desktop feed. Tap **Request size** and **Request fps** to cycle options. Set both to **Auto** for device defaults. **Apply + restart** reopens the camera and resets the standing reference. **Cancel** discards edits and **Defaults** selects the initial values. Stop recording or cancel the timer before editing.

- **Requested** shows the active request. **Input** is the actual camera size and **View** is the upright size. Requested FPS differs from the inference FPS shown during capture.
- **Pixels** (default) rotates the input before inference. **Points** (experimental) rotates landmarks after inference. Both save upright video. Return to Pixels if tracking becomes unreliable.
- With recording off, hold orientation and model fixed. Compare Pixels and Points at 640×480, 30 fps. Then request 480×640 and check Input. The camera timing breakdown covers `Read` (pixel acquisition), `Orient` (row order and rotation), `Set` (texture copy) and `Apply` (texture update call).

**Measure recording overhead** by filtering Android Logcat, the Xcode debug console, or the Unity Console for `PoseLab: Perf`. Keep the same model and avatar for about 10 seconds each before, during and after recording. Live logs appear roughly every two seconds. Transitions can produce shorter windows.

- `FPS` counts inference inputs per second. Times are mean milliseconds per input over `n` samples. The first inference during a model switch is excluded.
- `Camera` covers frame acquisition and orientation, `Inference` runs the tracker, `Diagnostic` covers preview filtering and standing calibration, `Solve` covers live pose estimation and `Avatar` includes updates between inputs. GPU rendering and frame waits are outside these timings.
- `Record` totals `Prep` (image conversion), `JPEG` (compression), `JSON` (sample serialization) and `Write` (CSV formatting, writes and periodic flushes).

Face the camera and position yourself so your head and both feet are in view. Slowly raise one arm. Look for **Tracking** and a skeleton that follows your arm.

- Use **Next camera** to switch devices. **Mirror ON / OFF** flips the preview.
- You can record with **NO REFERENCE** displayed. To measure your standing tilt, click **Set upright / 1.5 s** and stand straight until the measurement completes.

### Drive the avatar without recording

Click **Avatar: Off** at the top right of the camera view to cycle through **Standard → SD → SuperSD → Off**. Face the camera with your whole body in view and your arms down. When **Neutral: Ready** appears, reach forward. The middle panel shows the front view and the right panel shows the side. Click **Reset** to acquire a new reference.

Live mode uses **Filtered, MakeHuman, Rest, Stance and XY + Z** without lookahead. It measures your resting pose automatically. **Set upright / 1.5 s** is for the skeleton view.

- **Blend: Fast** briefly blends the previous pose into the latest one. **Soft** takes longer and **Off** updates immediately.
- **Smooth** reduces jitter. **Foot Lock** reduces sliding when a foot is planted.
- **Root** cycles through **InPlace** (default), **Horizontal** (left/right), **GroundPlane** (left/right and depth) **Full** (adds vertical travel), and **TorsoX** (experimental lateral motion with cropped legs). Live and replay share this setting. Look to the right of **Lens** in live view or **Stance** in replay. Try Horizontal first for side steps.
  - For **TorsoX**, stand upright for half a second with your face, shoulders and hips visible. Leave at least 15% of the image height below both hips. Keep your distance from the camera constant and try **Foot Lock OFF** when feet are cropped.
  - For other movement modes, keep the camera fixed and stand briefly with both ankles in view. When **Stand still** disappears, the hip midpoint becomes the origin. Use **Reset** to recenter live. Replay computes the origin from the start of the clip.
  - Depth uses apparent body size and assumes a 50° vertical field of view in Ortho. Bending and turning can produce false depth motion. Full follows hip height, so the feet may float or sink.
- **Lens: Ortho** uses orthographic projection. For a camera tilted slightly upward, try the 50° vertical field of view and 10° elevation preset. Stand with your arms down again after switching.

## 3. Record a short movement

**Record saves camera images, including the background, and pose data locally.** Check the preview for anything you want to keep out of the recording.

1. Click **Record** at the bottom left. Check that **REC** appears and the frame count increases.
2. Stand still with your arms down for about two seconds. Slowly extend one arm toward the camera at shoulder height. Hold briefly, then bring it back. Keep your hand in view.
3. Click **Stop recording**. When you see **Saved … frames** and a recording name, stay in Unity Play mode and click **Replay**.

**For a hands-free take**, use **Record 30 s / 5 s delay** at the bottom right instead of Record. You have five seconds to step back. Recording stops automatically after 30 seconds. Use **Cancel timer** before it starts or **Stop recording** during capture. The prompts guide you through standing still, shifting weight with both feet planted, stepping sideways and back, alternating knee lifts, turning and facing forward again, then standing still.

The recording keeps the camera video and raw detections. Avatar rendering and correction settings are not baked into it. To match the live defaults, use **Recorded**, **All frames**, **Filtered**, **Hand overlap ON**, **MakeHuman**, **Neutral: Rest**, **Stance ON**, **XY + Z**, **L/R: ON** and **Lookahead OFF**. Open **SIDE**, set **Offscreen ON** and match the lens. Check **Blend: Fast**, **Smooth ON**, **Foot Lock ON** and the same **Root** mode. Foot Lock starts on in live view and off in Desktop replay. Replay starts without any tracking history from before recording.

## 4. Play the motion on an avatar

| Action | What to look for |
| --- | --- |
| Click **Compare IK** at the bottom, then select **Full Body**. | The button changes to **Original view**. **Avatar: Off** appears at the top right. |
| Select **Filtered**, then **XY + Z**. | The solver uses depth hints alongside image coordinates. Leave **Source: Recorded** selected. |
| Click **Avatar: Off** once. | The label changes to **Avatar: Standard**. On frames with a complete pose, the front and side panels show a mannequin. |
| Click **Play** at the bottom, then **Pause** when your arm is extended. | Use the slider or **<** and **>** to step through the motion. In **SIDE**, check how far your wrist reaches in front of your shoulder. |

Click **Avatar: Standard** to switch to **Avatar: SD**. Compare the elbow bend and the reach of the two avatars at the same instant.

| Standard | SD |
| :---: | :---: |
| <img src="images/standard.png" width="210" alt="Standard avatar reaching forward in profile"> | <img src="images/sd.png" width="210" alt="Short-limbed avatar reaching forward in the same pose"> |

## 5. Compare depth estimates

While paused, click **Avatar: SD** to see **SuperSD**, a 72 cm tall rig with a 36 cm head. Standard and SD stand about 177 cm and 126 cm tall. Click **Avatar: SuperSD** to return to **Avatar: Off**. Select **Overlay**. Gold shows the raw skeleton. Switch between **XY** (green) and **XY + Z** (blue). The arm may look similar from the front. Which way does it point from the side?

Even with depth hints, the solver can mistake a forward reach for a backward movement. Click **Back to camera** to record another take, or exit Unity Play mode to finish.

## Troubleshooting

| Symptom | What to try |
| --- | --- |
| **Camera access denied** / **No camera found** | Allow camera access for the Unity Editor in your OS, check the connection and click **Retry camera**. |
| **Looking for a person** / **No pose** | Check lighting and full-body framing. During replay, seek to a frame where your whole body is visible. |
| **Replay** is disabled | Stop recording first. You need at least one saved frame. |
| **Source: Recorded** is disabled | This is expected. Switching sources requires separately generated comparison data. Use **Inference settings** in the camera view to change the live tracker. |
| **Avatar: Off** is missing | Look at the top right in the live camera view. In replay, choose **Compare IK → Full Body**. While active, the button shows the current rig name. |

## Find your recording

In the Editor's camera view, click **Open folder** to locate `PoseLabRecordings/`. Each session contains `camera.mjpeg` (video), `poses.jsonl` (poses and timestamps) and `summary.csv` (diagnostics). **Hide video** only changes the display. The saved video remains on disk.

**Transfer a recording from Android 10 or later to a PC**

1. Stop recording and choose a session with **Clips → Older / Newer** in the mobile layout.
2. Tap **Export to Downloads** and wait for **ZIP saved to Downloads**. The original stays in the app. The ZIP includes camera footage, so take care when sharing it.
3. Copy `PoseLab_<timestamp>.zip` from Downloads to your PC. Extract it into `PoseLabRecordings/` at the Unity project root. Check that you have `PoseLabRecordings/<timestamp>/poses.jsonl` without an extra nested folder. Restart Play mode in the Editor and select the recording.

For more experiments, open your local copy of [PoseLab_Guide.html](../PoseLab_Guide.html) in a browser. “Recording A”, “Recording B” and similar labels refer to private development recordings. The original footage and per-frame pose data are not publicly available. Frame numbers such as #1423 refer to those clips. In your own recording, look for the same movement.
