using System;
using UnityEngine;

namespace LibMotionCap
{
    /// <summary>
    /// 映像を止めず、次の画像で推論器の変更を検証する。カメラの所有権は呼び出し側にある。
    /// <para>Validates tracker changes on the next frame. The caller owns the video source.</para>
    /// </summary>
    public sealed class PoseSession : IDisposable
    {
        // 初回推論前は null。結果は次の Detect までに読み取り、外部で破棄しない。
        // Null before first inference. Borrow results until the next Detect. Do not dispose separately.
        public PoseTracker Active { get; private set; }
        // 次の Detect まで有効。未検出時にも時刻と寸法を渡す。
        // Borrow until the next Detect. Misses retain the frame time and upright size.
        public PoseFrame LastFrame { get; private set; }
        public InferenceSettings Requested { get; private set; }
        public InferenceSettings? Pending { get; private set; }
        public bool AllowCpuFallback { get; }
        public bool UsingFallback => Requested.Backend == PoseBackend.GPU && Active?.Backend == PoseBackend.CPU;
        // 直近の Detect のみ。 / Diagnostics for the most recent Detect call.
        public Exception GpuError { get; private set; }
        public Exception SwitchError { get; private set; }
        bool disposed;

        public PoseSession(InferenceSettings settings, bool allowCpuFallback=false)
        {
            Requested = settings;
            AllowCpuFallback = allowCpuFallback;
        }

        /// <summary>
        /// 次回の推論先を予約する。CPUへ退避中のGPU再試行も明示的に予約する。
        /// <para>Stage a change or explicitly retry GPU after a fallback.</para>
        /// </summary>
        public void Request(InferenceSettings settings)
        {
            if (disposed) throw new ObjectDisposedException(nameof(PoseSession));
            if (Active == null || (Active.Model == settings.Model && Active.Backend == settings.Backend))
            {
                Requested = settings;
                Pending = null;
            }
            else Pending = settings;
        }

        public void CancelPending() => Pending = null;

        /// <summary>
        /// 同じ画像で切替・再試行を行う。人物がいない場合も推論成功として扱う。
        /// <para>Switch or retry on the same input. False means no pose, not a failed switch.</para>
        /// </summary>
        public bool Detect(in VideoFrame video) => Detect(video.Texture,video.TimestampMs,video.Rotation);

        public bool Detect(Texture2D frame, long milliseconds, int clockwise=0)
        {
            if (disposed) throw new ObjectDisposedException(nameof(PoseSession));
            if (!frame) throw new ArgumentNullException(nameof(frame));
            if (clockwise!=0 && clockwise!=90 && clockwise!=180 && clockwise!=270)
                throw new ArgumentOutOfRangeException(nameof(clockwise));
            GpuError = SwitchError = null;
            LastFrame=default;
            bool detected=DetectCore(frame,milliseconds,clockwise);
            bool swap=clockwise==90 || clockwise==270;
            LastFrame=new PoseFrame {
                TimestampMs=milliseconds, Detected=detected,
                Width=swap ? frame.height : frame.width, Height=swap ? frame.width : frame.height,
                ImagePoints=detected ? Active.ImagePoints : null, WorldPoints=detected ? Active.WorldPoints : null,
                Visibility=detected ? Active.Visibility : null, Presence=detected ? Active.Presence : null
            };
            return detected;
        }

        bool DetectCore(Texture2D frame,long milliseconds,int clockwise)
        {
            if (Active == null || Pending.HasValue)
            {
                var target = Pending ?? Requested;
                Pending = null;
                bool detected = false;
                PoseTracker next = null;
                try
                {
                    next = Start(target,frame,milliseconds,clockwise,out detected);
                }
                catch (Exception ex) when (Active != null)
                {
                    // 変更失敗時は元の要求と推論器で続行する。
                    // Keep the previous request and process this frame with the original tracker.
                    SwitchError = ex;
                }
                if (next != null)
                {
                    Requested = target;
                    if (next != Active)
                    {
                        Commit(next);
                        return detected;
                    }
                }
            }
            try { return Active.Detect(frame,milliseconds,clockwise); }
            catch (Exception ex) when (AllowCpuFallback && Active.Backend == PoseBackend.GPU)
            {
                GpuError = ex;
                Commit(Prepare(new InferenceSettings(Active.Model),frame,milliseconds,clockwise,out bool detected));
                return detected;
            }
        }

        PoseTracker Start(InferenceSettings target, Texture2D frame, long ms, int rotation, out bool detected)
        {
            try { return Prepare(target,frame,ms,rotation,out detected); }
            catch (Exception ex) when (AllowCpuFallback && target.Backend == PoseBackend.GPU)
            {
                GpuError = ex;
                if (Active?.Backend == PoseBackend.CPU && Active.Model == target.Model)
                {
                    detected = false;
                    return Active;
                }
                return Prepare(new InferenceSettings(target.Model),frame,ms,rotation,out detected);
            }
        }

        // 初回推論の例外では候補だけを破棄する。
        // Only the candidate is discarded if its first inference throws.
        static PoseTracker Prepare(InferenceSettings settings, Texture2D frame, long ms, int rotation, out bool detected)
        {
            var candidate = new PoseTracker(settings);
            try { detected = candidate.Detect(frame,ms,rotation); }
            catch { candidate.Dispose(); throw; }
            return candidate;
        }

        void Commit(PoseTracker candidate)
        {
            var previous = Active;
            Active = candidate;
            previous?.Dispose();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Pending = null;
            Active?.Dispose();
            Active = null;
            LastFrame = default;
        }
    }
}
