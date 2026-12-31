# How a 100° knee bend became 3°

[日本語](lessons-learned.ja.md) · [Try PoseLab](first-steps.md)

When we mapped motion from a single camera onto a Unity avatar, the avatar sometimes looked fine from the front but stood with bent knees in the side view. We added a correction to help it stand upright. Then we noticed it straightening knees that were supposed to bend.

Was that a limitation of a single camera? A bad depth estimate from MediaPipe? A mistake in our conversion from landmarks to joint angles? We started with one question. **Could we reproduce the failure without running MediaPipe?**

## We gave the solver the right answer. It still got it wrong.

We bent the standard avatar’s knee by 100°, taking a straight leg as 0°. We fed the rig’s 3D joint positions and their 2D projections directly into our preprocessing and inverse kinematics (IK) pipeline. We kept the pose fixed and changed the viewing angle.

| View | Estimated knee flexion before the fix |
|---|---:|
| Head-on | 3.0° |
| 45° from the front | 92.0° |
| 80° from the front | 99.7° |

From the front, the hip, knee and ankle can line up in the image even when the knee points straight toward the camera. In this test, though, we had supplied the correct depth as well. Turning off the standing correction (Stance) made no difference on that frame. Our own pipeline could reproduce the failure all by itself.

We changed how we choose a solution for each leg. When the leg looks short in projection and the hip-to-knee and knee-to-ankle segments consistently point in opposite directions in depth, we favor the solution that uses Z and ease off the straightening correction. On that same frame, the estimate went from **3.01° to 99.94°**.

That one frame makes a great demo. The mean absolute error in knee flexion across all the front-view synthetic motions tells a more cautious story.

| Input | Before | After |
|---|---:|---:|
| Ground-truth coordinates from the rig | 11.00° | 2.71° |
| MediaPipe estimates from rendered images, pooled across Lite, Full and three image noise conditions | 11.12° | 10.66° |

With MediaPipe in the loop, the improvement was 0.46°. Testing with exact inputs helped us isolate a bug. Testing with estimated inputs showed how much the fix helped under those conditions. We had no independent measurements of knee angles in our real camera recordings.

## Where Z helped

> “Recording A”, “Recording B” and similar labels refer to private development recordings. The original footage and per-frame pose data are not publicly available. Frame numbers refer to positions within those clips.

Two solutions can have almost the same elbow angle while putting the wrist on opposite sides of the elbow in depth. We saw this around frame 1423 of recording B. Both solutions looked plausible in the front view and on the angle readout.

Depth also helped us decide when to stop correcting left-right swaps. If we rely too heavily on the previous pose, the solver can pull someone back to face the camera as they turn away. We now clear the left-right history when the shoulders and hips both appear narrow in the image and the ears and shoulders show substantial left-right depth differences in the same direction for 60 milliseconds. What matters here is whether the ears and shoulders agree on which side is closer. We can use that information without knowing exactly how far either ear is from the camera.

## Can Visibility tell us who we’re tracking?

A wrist hidden behind someone’s back can have low Visibility and still follow a plausible path. A landmark with high Visibility can jump in a single frame. We keep a stable but obscured wrist as a weak constraint and reduce the weight of observations that jump or imply implausible bone lengths. We call this weight Reliability. It is not a calibrated probability of being correct.

It gets harder when the detector **consistently tracks the wrong subject**. At the start of recording B, it interpreted an object on the floor as a person lying down. We’ve also seen a detector follow a shadow on the floor in other work. We don’t know that a shadow caused the error in B. Rejecting everything that stays still would also reject a real person sitting quietly. Reacquiring the intended subject remains an open problem.

## The next time a pose looks wrong

In PoseLab, start with the same frame in the front and side views. Overlay the raw landmarks and the corrected skeleton. Switch between XY and XY+Z. Even if the angles agree, check whether the wrists or ankles have switched sides in depth. Finally, if you can recreate the pose on a rig, try feeding the exact coordinates into the solver.

That last test proved especially useful when we were sure MediaPipe had done it again.

### Experiment notes

- The [issue log](../ISSUES.md) covers the synthetic test (MC-065), real camera observations (MC-063), turns (MC-024) and false detections (MC-007). The synthetic test used Filtered, MakeHuman, orthographic projection and no lookahead.
- The [design notes](../Assets/libMotionCap/DESIGN.md) describe LandmarkReliability and the elbow and knee depth experiments. Both documents are in Japanese.
