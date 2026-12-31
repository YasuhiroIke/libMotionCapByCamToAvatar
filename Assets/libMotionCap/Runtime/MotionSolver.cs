using System;
using UnityEngine;

namespace LibMotionCap
{
    /// <summary>
    /// ストリームごとに生成。入力履歴は Push だけで進め、表示や送信は任意の頻度で行う。
    /// <para>One solver per stream. Only Push advances observation history.</para>
    /// </summary>
    public sealed class MotionSolver : IDisposable
    {
        public MotionSettings Settings { get; }
        public TrackingState State => info.State;
        public TrackingInfo Tracking => info;
        public PoseQuality Quality => info.Quality;
        public bool NeutralReady => info.NeutralReady;
        public Vector3 ObservedRootOffset { get; private set; }
        public event Action<TrackingState> StateChanged;
        public RootMotionMode RootMotion { get; set; }
        public InterpolationMode Interpolation { get; set; }
        bool smoothing;
        // 平滑化の切替では、骨長、原点、直立基準を維持する。
        // Preserve proportions, origin and calibration when toggling smoothing.
        public bool Smoothing
        {
            get => smoothing;
            set
            {
                if(smoothing==value) return;
                smoothing=value;
                filter.Reset();
                blendable=false;
                Generation++;
            }
        }

        readonly HumanoidPoseSource encoder;
        readonly PoseDirectionFilter filter=new PoseDirectionFilter();
        readonly HipMotion hip=new HipMotion();
        readonly TorsoMotion torso=new TorsoMotion();
        readonly NeutralPoseReference neutral=new NeutralPoseReference();
        readonly PoseHistory history=new PoseHistory();
        readonly BodyLandmarks body=new BodyLandmarks();
        readonly Vector3[] points=new Vector3[33];
        static LandmarkSample Buffer() => new LandmarkSample {
            image=new Vector3[33],world=new Vector3[33],visibility=new float[33],presence=new float[33]
        };
        readonly LandmarkSample[] samples={Buffer(),Buffer()};
        readonly LimbPipeline.Estimate[,] estimates=new LimbPipeline.Estimate[2,4];
        readonly PoseCamera camera;
        Action<int> step;
        int index;
        TrackingInfo info;
        long last;
        bool valid, blendable, disposed;
        internal MotionPose Current, Previous;
        internal int Generation { get; private set; }

        public MotionSolver() : this(MotionSettings.Default) { }
        public MotionSolver(MotionSettings settings)
        {
            if(settings.HoldMissingMs<0 || settings.LostAfterMs<=0 || settings.HoldMissingMs>settings.LostAfterMs)
                throw new ArgumentOutOfRangeException(nameof(settings));
            Settings=settings;
            smoothing=settings.Smoothing;
            RootMotion=settings.RootMotion;
            Interpolation=settings.Interpolation;
            camera=settings.Perspective ? (settings.Camera.InverseFocal==0 ?
                new PoseCamera(53.130102f,settings.Camera.Elevation) : settings.Camera) : default;
            encoder=new HumanoidPoseSource();
            Reset();
        }

        void Transition(TrackingState state)
        {
            if(info.State==state) return;
            info.State=state;
            StateChanged?.Invoke(state);
        }

        // 人物・映像の変更時に原点、接地、IK をまとめてリセットする。
        // Start a fresh stream, including origins, contact and IK history.
        public void Reset()
        {
            if(disposed) throw new ObjectDisposedException(nameof(MotionSolver));
            Generation++;
            neutral.Reset();
            filter.Reset();
            hip.Reset();
            torso.Reset();
            index=-1;
            ObservedRootOffset=default;
            last=-1;
            valid=blendable=false;
            info=new TrackingInfo { State=State, LastDetectedMs=-1, LastAcceptedMs=-1 };
            var policy=new LimbPipeline.Options {
                Online=true, Filtered=true, Balance=true, Recover=true, Split=true,
                Adaptive=true, Facing=true, Reach=true,
                CorrectJumps=Settings.CorrectJumps, HoldCollapsedPose=Settings.HoldCollapsedPose
            };
            step=LimbPipeline.CreateStep(samples,estimates,policy,Settings.Stance,
                Settings.BoneProfile==BoneProfile.MakeHuman,Settings.Neutral,Settings.DetectHandOverlap,
                camera,true,Settings.CorrectSides,false,neutral);
            Transition(TrackingState.Initializing);
        }

        public void ResetCalibration()
        {
            neutral.Reset();
            info.NeutralReady=false;
        }

        // 未検出も1入力として渡す。巻き戻し時は Reset する。
        // Push misses too. Reset before seeking backwards.
        public void Push(in PoseFrame frame)
        {
            if(disposed) throw new ObjectDisposedException(nameof(MotionSolver));
            long ms=frame.TimestampMs;
            if(ms<0 || ms<=last) throw new ArgumentOutOfRangeException(nameof(frame),"Timestamps must increase. Reset before seeking.");
            if(frame.Detected && (frame.Width<=0 || frame.Height<=0 || frame.ImagePoints?.Length!=33 ||
                frame.WorldPoints?.Length!=33 || frame.Visibility?.Length!=33 ||
                (frame.Presence!=null && frame.Presence.Length!=33)))
                throw new ArgumentException("Expected 33 upright landmarks.",nameof(frame));
            bool returning=State==TrackingState.Lost || (last>=0 && ms-last>Settings.LostAfterMs);
            last=ms;
            if(index==1)
            {
                (samples[0],samples[1])=(samples[1],samples[0]);
                for(int k=0;k<4;k++) estimates[0,k]=estimates[1,k];
            }
            else index++;
            for(int k=0;k<4;k++) estimates[index,k]=default;
            var sample=samples[index];
            sample.ms=ms;
            sample.detected=frame.Detected;
            sample.width=frame.Width;
            sample.height=frame.Height;
            info.Quality=default;
            info.NeutralReady=info.RootReady=false;
            if(!frame.Detected) { ObservedRootOffset=default; Miss(ms); return; }
            info.LastDetectedMs=ms;
            Array.Copy(frame.ImagePoints,sample.image,33);
            Array.Copy(frame.WorldPoints,sample.world,33);
            Array.Copy(frame.Visibility,sample.visibility,33);
            if(frame.Presence!=null) Array.Copy(frame.Presence,sample.presence,33);
            else Array.Fill(sample.presence,-1f);
            step(index);
            info.Quality=estimates[index,0].quality;
            info.NeutralReady=estimates[index,0].ready;
            body.Reconstruct(sample,estimates,index,camera,Settings.DepthMode==DepthMode.XYWithZ);
            var change=history.Update(sample.image,sample.width,sample.height,ms,index==0);
            var offset=hip.Update(sample.image,sample.width,sample.height,ms,camera);
            float x=torso.Update(sample.image,sample.visibility,sample.width,sample.height,ms);
            bool useTorso=RootMotion==RootMotionMode.TorsoX;
            info.RootReady=useTorso ? torso.Ready : hip.Ready;
            // 四肢が見切れても、腰の観測は独立して使える。
            // A missing limb does not invalidate a usable root observation.
            ObservedRootOffset=HipMotion.Select(useTorso ? new Vector3(-x,0,0) :
                new Vector3(-offset.x,offset.y,offset.z),RootMotion);
            if(body.Count!=4) { Miss(ms); return; }
            if(info.Quality.TrackBreak) filter.Reset();
            for(int i=0;i<33;i++)
            {
                var p=body.OnView(i,true);
                points[i]=new Vector3(-p.x,p.y,-p.z);
            }
            if(Smoothing) filter.Apply(points,ms);
            if(!encoder.TryGetPose(points,ref Previous.HumanPose)) { Miss(ms); return; }
            blendable=valid && !returning && !info.Quality.TrackBreak && index>0 &&
                samples[0].detected && Current.TimestampMs==samples[0].ms && Current.RootMode==RootMotion;
            (Previous,Current)=(Current,Previous);
            valid=true;
            Current.TimestampMs=ms;
            Current.Quality=info.Quality;
            Current.RootMode=RootMotion;
            Current.RootReady=info.RootReady;
            Current.RootOffset=ObservedRootOffset;
            var raw=body.Raw;
            bool Seen(int i) => Mathf.Abs(raw[i].x)<.5f*body.Aspect && Mathf.Abs(raw[i].y)<.5f &&
                (body.Visibility[i]<0 || body.Visibility[i]>.15f);
            Current.Feet=new FootObservation {
                Left=raw[27],Right=raw[28],LeftVisible=Seen(27),RightVisible=Seen(28),Change=change,
                Scale=((Vector2)(raw[11]+raw[12]-raw[23]-raw[24])).magnitude*.5f
            };
            if(!info.Quality.PoseHeld) info.LastAcceptedMs=ms;
            Current.State=info.Quality.PoseHeld ? TrackingState.Holding :
                returning ? TrackingState.Recovering : TrackingState.Tracking;
            Transition(Current.State);
        }

        void Miss(long ms)
        {
            filter.Reset();
            blendable=false;
            if(valid && ms-Current.TimestampMs<=Settings.HoldMissingMs) Transition(TrackingState.Holding);
            else
            {
                valid=false;
                Transition(info.LastAcceptedMs<0 ? TrackingState.Searching : TrackingState.Lost);
            }
        }

        // カメラ停止も通知する。描画回数は推定履歴に影響しない。
        // Signal a stalled stream without advancing the filters.
        public void Tick(long timestampMs)
        {
            if(disposed) throw new ObjectDisposedException(nameof(MotionSolver));
            if(last<0) Transition(TrackingState.Searching);
            else if(timestampMs-last>Settings.LostAfterMs ||
                (valid && Current.TimestampMs!=last && timestampMs-Current.TimestampMs>Settings.HoldMissingMs))
            {
                valid=blendable=false;
                Transition(info.LastAcceptedMs<0 ? TrackingState.Searching : TrackingState.Lost);
            }
        }

        internal bool CanDisplay => !disposed && valid;

        internal float Weight(double ms)
        {
            if(!blendable || Interpolation==InterpolationMode.None) return 0;
            long interval=Current.TimestampMs-Previous.TimestampMs;
            if(interval<=0 || interval>230) return 0;
            bool quick=Interpolation==InterpolationMode.Quick;
            float window=quick ? Mathf.Min(75f,.65f*interval) : Mathf.Min(110f,.8f*interval);
            return (quick ? .68f : .85f)*Mathf.Clamp01(1-(float)(ms-Current.TimestampMs)/window);
        }

        public bool TryGetPose(ref MotionPose pose) => CopyPose(0,ref pose);
        public bool Evaluate(long timestampMs,ref MotionPose pose) => CopyPose(Weight(timestampMs),ref pose);

        // 通信向けの筋肉値を補間。Driver は受け側リグの関節回転を直接補間する。
        // Blend muscle channels for transport. The driver blends rotations on the target rig.
        bool CopyPose(float t,ref MotionPose pose)
        {
            if(!CanDisplay) return false;
            var muscles=pose.HumanPose.muscles;
            pose=Current;
            pose.State=State;
            var src=Current.HumanPose.muscles;
            if(muscles==null || muscles.Length!=src.Length) muscles=new float[src.Length];
            pose.HumanPose.muscles=muscles;
            if(t==0) Array.Copy(src,muscles,src.Length);
            else
            {
                var prev=Previous.HumanPose;
                for(int i=0;i<src.Length;i++) muscles[i]=Mathf.Lerp(src[i],prev.muscles[i],t);
                pose.HumanPose.bodyPosition=Vector3.Lerp(Current.HumanPose.bodyPosition,prev.bodyPosition,t);
                pose.HumanPose.bodyRotation=Quaternion.Slerp(Current.HumanPose.bodyRotation,prev.bodyRotation,t);
                if(Current.RootReady && Previous.RootReady)
                    pose.RootOffset=Vector3.Lerp(Current.RootOffset,Previous.RootOffset,t);
            }
            return true;
        }

        public void Dispose()
        {
            if(disposed) return;
            disposed=true;
            encoder.Dispose();
        }
    }
}
