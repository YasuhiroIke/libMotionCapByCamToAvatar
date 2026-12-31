# MediaPipe Pose Landmarker models

Google's [Pose Landmarker documentation](https://ai.google.dev/edge/mediapipe/solutions/vision/pose_landmarker) lists the Full and Lite models. Both are distributed under the [Apache License 2.0](LICENSE-APACHE-2.0.txt). This notice covers the model bundles in Resources/libMotionCap, separately from the [Unity plugin](LICENSE.md).

The files below are the original float16 version 1 bundles. Only the filename extension changed from .task to .bytes for Unity. The SHA-256 values identify the files included in this project.

## Full

- [pose_landmarker_full.bytes](../../Resources/libMotionCap/pose_landmarker_full.bytes)
- [Google download](https://storage.googleapis.com/mediapipe-models/pose_landmarker/pose_landmarker_full/float16/1/pose_landmarker_full.task) · [Model card](https://huggingface.co/litert-community/MediaPipe-PoseLandmarker-Full/blob/e356612f3ba14ec42a14f14d0d7d0a14d450de59/README.md)
- SHA-256: 5134a3aad27a58b93da0088d431f366da362b44e3ccfbe3462b3827a839011b1

## Lite

- [pose_landmarker_lite.bytes](../../Resources/libMotionCap/pose_landmarker_lite.bytes)
- [Google download](https://storage.googleapis.com/mediapipe-models/pose_landmarker/pose_landmarker_lite/float16/1/pose_landmarker_lite.task) · [Model card](https://huggingface.co/litert-community/MediaPipe-PoseLandmarker-Lite/blob/105f65fd3484e46a25fe517a3722932d4392083c/README.md)
- SHA-256: 59929e1d1ee95287735ddd833b19cf4ac46d29bc7afddbbf6753c459690d574a

## Verification on 2026-12-28

Both bundled files matched the Google downloads byte for byte. The Lite bundle also matched the model card repository. For Full, only the ZIP timestamps differed between the two distribution sources. Both internal TensorFlow Lite files were identical. A [MediaPipe collaborator also confirmed the license for Full version 1](https://github.com/google-ai-edge/mediapipe/issues/6306).
