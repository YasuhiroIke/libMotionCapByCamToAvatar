using System;
using Mediapipe.Tasks.Core;
using Mediapipe.Tasks.Vision.Core;
using Mediapipe.Tasks.Vision.PoseLandmarker;
using UnityEngine;

namespace LibMotionCap
{
    public enum PoseBackend { CPU, GPU }

    /// <summary>
    /// モデルと推論先をまとめて指定する。既定値は Full / CPU。
    /// <para>Model and inference backend for one tracker. Defaults to Full / CPU.</para>
    /// </summary>
    [Serializable]
    public struct InferenceSettings
    {
        public PoseModelVariant Model;
        public PoseBackend Backend;

        public InferenceSettings(PoseModelVariant model, PoseBackend backend=PoseBackend.CPU)
        {
            Model = model;
            Backend = backend;
        }
    }

    // One tracker per continuous video stream. Results are reused on each call.
    public sealed class PoseTracker : IDisposable
    {
        readonly PoseLandmarker detector;
        public InferenceSettings Settings { get; }
        public PoseModelVariant Model => Settings.Model;
        public PoseBackend Backend => Settings.Backend;
        PoseLandmarkerResult result = PoseLandmarkerResult.Alloc(1);
        long last = -1;
        public Vector3[] ImagePoints { get; } = new Vector3[33];
        public Vector3[] WorldPoints { get; } = new Vector3[33];
        public float[] Visibility { get; } = new float[33];
        public float[] Presence { get; } = new float[33];
        readonly LandmarkReliability reliability = new LandmarkReliability();
        public float[] Reliability => reliability.Values;

        /// <summary>
        /// 連続した映像1本に対し、Full モデルで推論器を初期化する。
        /// <para>Initializes the Full model for one continuous video stream.</para>
        /// </summary>
        public PoseTracker() : this(PoseModelVariant.Full) { }

        /// <summary>
        /// 指定したモデルで新しい追跡を開始する。
        /// <para>Starts a fresh tracking session using the selected model.</para>
        /// </summary>
        public PoseTracker(PoseModelVariant model) : this(model,PoseBackend.CPU) { }

        // 画像入力はCPUのまま、推論用のDelegateだけを選ぶ。
        // Select the inference delegate independently of the CPU image input.
        public PoseTracker(PoseModelVariant model, PoseBackend backend) : this(new InferenceSettings(model,backend)) { }

        /// <summary>
        /// 指定された設定のコピーで初期化する。推論先の自動変更は行わない。
        /// <para>Creates a tracker from a settings snapshot without automatic backend fallback.</para>
        /// </summary>
        public PoseTracker(InferenceSettings settings)
        {
            Settings = settings;
            var target = settings.Backend switch {
                PoseBackend.CPU => BaseOptions.Delegate.CPU,
                PoseBackend.GPU => BaseOptions.Delegate.GPU,
                _ => throw new ArgumentOutOfRangeException(nameof(settings.Backend))
            };
            var options = new BaseOptions(target,modelAssetBuffer: PoseModel.Load(settings.Model).bytes);
            detector = PoseLandmarker.CreateFromOptions(new PoseLandmarkerOptions(options, RunningMode.VIDEO));
        }

        /// <summary>
        /// 画像と時刻を渡し、画像座標とワールド座標の両方で33点が得られたら true を返す。結果配列は再利用される。
        /// <para>Returns true when all 33 image and world points are available for the timestamped frame. Result arrays are reused.</para>
        /// </summary>
        public bool Detect(Texture2D frame, long milliseconds) => Detect(frame,milliseconds,0);

        // 推論後に正立座標へ戻す。画像はY下向き、WorldはY上向き。
        // Rotate outputs after inference. Image Y points down, world Y points up.
        public bool Detect(Texture2D frame, long milliseconds, int clockwise)
        {
            if (clockwise!=0 && clockwise!=90 && clockwise!=180 && clockwise!=270)
                throw new ArgumentOutOfRangeException(nameof(clockwise));
            float aspect=(float)frame.width/frame.height;
            using var image = new Mediapipe.Image(frame);
            last = Math.Max(last + 1, milliseconds);
            if (!detector.TryDetectForVideo(image, last, null, ref result) ||
                result.poseLandmarks.Count == 0 || result.poseWorldLandmarks.Count == 0) return false;
            var screen = result.poseLandmarks[0].landmarks;
            var world = result.poseWorldLandmarks[0].landmarks;
            if (screen.Count != 33 || world.Count != 33) return false;
            for (int i = 0; i < 33; ++i)
            {
                var s = screen[i];
                var p = world[i];
                // Image Z is normalized by image width. / 画像 Z は横幅基準。
                ImagePoints[i] = clockwise switch {
                    90 => new Vector3(1-s.y,s.x,s.z*aspect),
                    180 => new Vector3(1-s.x,1-s.y,s.z),
                    270 => new Vector3(s.y,1-s.x,s.z*aspect),
                    _ => new Vector3(s.x,s.y,s.z)
                };
                WorldPoints[i] = clockwise switch {
                    90 => new Vector3(-p.y,-p.x,p.z),
                    180 => new Vector3(-p.x,p.y,p.z),
                    270 => new Vector3(p.y,p.x,p.z),
                    _ => new Vector3(p.x,-p.y,p.z)
                };
                Visibility[i] = s.visibility ?? -1;
                Presence[i] = s.presence ?? -1;
            }
            reliability.Update(ImagePoints,Visibility,Presence,clockwise==90 || clockwise==270 ? 1/aspect : aspect,last);
            return true;
        }

        /// <summary>
        /// 推論器のネイティブリソースを解放する。
        /// <para>Releases native detector resources.</para>
        /// </summary>
        public void Dispose() => ((IDisposable)detector).Dispose();
    }
}
