using System.Collections.Generic;
using UnityEngine;

namespace LibMotionCap
{
    [System.Serializable]
    public class LandmarkSample
    {
        public int width,height;
        public long ms;
        public bool detected;
        public Vector3[] image,world;
        public float[] visibility,presence;
        [System.NonSerialized] public float[] reliability;

        public PoseFrame AsFrame() => new PoseFrame {
            TimestampMs=ms, Width=width, Height=height, Detected=detected,
            ImagePoints=image, WorldPoints=world, Visibility=visibility, Presence=presence
        };
    }

    // ライブと録画で同じ四肢推定を使う。比較用のモード選択は呼び出し側に残す。
    // Shared limb estimation for live and stored observations. The caller selects the policy.
    public static class LimbPipeline
    {
        public struct Options
        {
            public bool Filtered, Balance, Recover, Split, Online, Paths, Adaptive, Facing, Reach;
            public bool CorrectJumps, HoldCollapsedPose;
            public System.Func<Vector2,Vector2,Vector2,float,float,float,float> Lift;
        }
        public struct Estimate
        {
            public LimbSolver.Result xy, assisted;
            public float raw;
            public float wristTrust;
            public float depthTrust;
            public bool depthHeld;
            public bool held, outside;
            // Bit 0: upper pairs exchanged, bit 1: lower pairs exchanged.
            public int swaps;
            public PoseQuality quality;
            internal LandmarkSample heldPose;
            public Vector2 middle, tip;
            public float stance, xyStance;
            public float StanceFor(bool assisted) => assisted ? stance : xyStance;
            public float baseLength;
            public float pitch;
            public bool ready;
            public bool Valid => xy.upper.sqrMagnitude > 0;
        }

        public static int Root(int limb) => limb < 2 ? 11+limb : 21+limb;

        static Vector2 Point(LandmarkSample s, int i)
        {
            var p = s.image[i];
            return new Vector2(p.x*s.width/s.height, -p.y);
        }

        static float Weight(LandmarkSample s, int i)
        {
            return s.reliability?[i] ?? LandmarkReliability.Observation(s.image[i],s.visibility[i],s.presence?[i] ?? -1);
        }

        // Approximate unforeshortened lengths from well-seen segments, pooling left and right.
        // 左右で観測しやすかった区間をまとめ、投影による短縮が小さい骨長を推定する。
        // Pools well-observed segments from both sides to estimate length with less foreshortening.
        static float Length(IReadOnlyList<LandmarkSample> clip, int start, int first, int stop)
        {
            var values = new List<float>();
            for(int f=first;f<stop;f++)
            {
                var s=clip[f];
                if (!s.detected) continue;
                for (int i=start; i<=start+1; i++)
                    if (Weight(s,i)>.7f && Weight(s,i+2)>.7f)
                        values.Add(Vector2.Distance(Point(s,i),Point(s,i+2)));
            }
            if (values.Count < 10) return 0;
            values.Sort();
            return values[Mathf.FloorToInt((values.Count-1)*.95f)];
        }

        static float ProjectedLeg(LandmarkSample s,int hip)
        {
            if (Weight(s,hip+2)<.5f || Weight(s,hip+4)<.5f) return 0;
            return Vector2.Distance(Point(s,hip),Point(s,hip+2))+
                Vector2.Distance(Point(s,hip+2),Point(s,hip+4));
        }

        // 推定履歴は入力ストリームごとに分離し、新しい観測でのみ更新する。
        // Each stream advances its own solver history once per new observation.
        public static System.Action<int> CreateStep(IReadOnlyList<LandmarkSample> clip, Estimate[,] result,
            Options options,bool standing,bool useMakeHuman,NeutralMode reference,bool detectHandOverlap,
            PoseCamera camera,bool offscreen,bool? correctSides,bool lookahead,NeutralPoseReference calibration=null)
        {
            var neutral=calibration ?? new NeutralPoseReference();
            var projection = new BodyProjectionScale();
            var stance = new StanceEstimate();
            bool balance = options.Balance;
            var filter = options.Filtered ? new PosePreprocessor { MinTorsoRatio=.15f, CorrectJumps=options.CorrectJumps, HoldCollapsedPose=options.HoldCollapsedPose, DetectHandOverlap=detectHandOverlap, CorrectSides=correctSides ?? true } : null;
            var weights=new LandmarkReliability();
            var clean = new LandmarkSample();
            bool recover = options.Recover, split = options.Split;
            var recoveryX=new LimbRecovery[4];
            var recoveryZ=new LimbRecovery[4];
            var identity=new LimbIdentity();
            var mx=new LimbMotion[4];
            var mz=new LimbMotion[4];
            var width=new OnlineBoneLength();
            bool online = options.Online, paths = options.Paths;
            bool adaptive = options.Adaptive, body = options.Facing;
            var torso = new FacingEstimate();
            var lengths = new float[4];
            var bones = new OnlineBoneLength[4];
            var quality = new DepthReliability[4];
            var xy = new LimbSolver[4];
            var z = new LimbSolver[4];
            var exits=new FrameExit[4];
            var tracking = new PoseHistory();
            var changes = lookahead ? new PoseHistory.Break[clip.Count] : null;
            for (int f=0; lookahead && f<clip.Count; f++)
            {
                var sample=clip[f];
                if(sample.detected) changes[f]=tracking.Update(sample.image,sample.width,sample.height,sample.ms);
            }
            bool started=false;
            return Step;
            void Step(int f)
            {
                var s=clip[f];
                if(!s.detected) return;
                var change=lookahead ? changes[f] : tracking.Update(s.image,s.width,s.height,s.ms);
                bool restart=started && change!=PoseHistory.Break.None;
                if(change==PoseHistory.Break.Subject)
                {
                    neutral.Reset();
                    for(int k=0;k<4;k++) bones[k]=new OnlineBoneLength();
                }
                if(change==PoseHistory.Break.Subject || change==PoseHistory.Break.Projection)
                {
                    projection.Reset();
                    width=new OnlineBoneLength();
                    if(!online && !useMakeHuman)
                    {
                        int stop=f+1;
                        while(stop<clip.Count && changes[stop]!=PoseHistory.Break.Subject &&
                            changes[stop]!=PoseHistory.Break.Projection) stop++;
                        for(int k=0;k<4;k++) lengths[k]=Length(clip,Root(k&2)+2*(k%2),f,stop);
                    }
                }
                if(change!=PoseHistory.Break.None)
                {
                    filter?.Reset();
                    weights.Reset();
                    stance=new StanceEstimate();
                    torso=new FacingEstimate();
                    identity=new LimbIdentity();
                    for(int k=0;k<4;k++)
                    {
                        exits[k]=new FrameExit();
                        xy[k]=z[k]=null;
                        mx[k]=new LimbMotion();
                        mz[k]=new LimbMotion();
                        recoveryX[k]=new LimbRecovery();
                        recoveryZ[k]=new LimbRecovery();
                        quality[k]=new DepthReliability();
                    }
                }
                started=true;
                int swaps=0;
                PoseQuality report=default;
                if(filter!=null)
                {
                    var next = lookahead && f+1<clip.Count && changes[f+1]==PoseHistory.Break.None ? clip[f+1] : null;
                    if (next!=null && (!next.detected || next.width!=s.width || next.height!=s.height)) next=null;
                    report=filter.Process(s.image,s.world,s.visibility,s.width,s.height,s.ms,
                        next?.image,next?.world,next?.ms ?? 0,s.presence);
                    swaps=report.Swaps;
                    // ライブ入力は2コマで上書きされる。保持区間ごとに一度だけ支点を保存する。
                    // Snapshot anchors once per hold because live input reuses two buffers.
                    if(report.PoseHeld && f>0 && clip[f-1].detected)
                    {
                        var held=result[f-1,0].heldPose ?? new LandmarkSample {
                            image=(Vector3[])filter.Image.Clone(), world=(Vector3[])filter.World.Clone()
                        };
                        for(int k=0;k<4;k++)
                        {
                            result[f,k]=result[f-1,k];
                            result[f,k].quality=report;
                            result[f,k].heldPose=held;
                        }
                        return;
                    }
                    clean.width=s.width;
                    clean.height=s.height;
                    clean.ms=s.ms;
                    clean.image=filter.Image;
                    clean.world=filter.World;
                    clean.visibility=filter.Visibility;
                    clean.presence=filter.Presence;
                    clean.reliability=filter.Reliability;
                    clean.detected=true;
                    s=clean;
                }
                else if(correctSides ?? recover)
                {
                    swaps=identity.Update(Point(s,11)-Point(s,12),Point(s,23)-Point(s,24),
                        Point(s,25)-Point(s,26),Point(s,27)-Point(s,28),s.ms);
                    if(swaps!=0) s=Relabel(s,swaps);
                }
                report.TrackBreak |= restart;
                if (filter==null)
                {
                    weights.Update(s.image,s.visibility,s.presence,(float)s.width/s.height,s.ms);
                    clean.width=s.width;
                    clean.height=s.height;
                    clean.ms=s.ms;
                    clean.image=s.image;
                    clean.world=s.world;
                    clean.visibility=s.visibility;
                    clean.presence=s.presence;
                    clean.reliability=weights.Values;
                    clean.detected=true;
                    s=clean;
                }
                for(int k=0;k<4;k++)
                {
                    result[f,k].swaps=swaps;
                    result[f,k].quality=report;
                    if (k<2) result[f,k].wristTrust=Weight(s,15+k);
                    if (report.Corrected!=0)
                    {
                        result[f,k].middle=s.image[Root(k)+2];
                        result[f,k].tip=s.image[Root(k)+4];
                    }
                }
                var sh=Point(s,11)-Point(s,12);
                float support=0;
                if (standing || reference!=NeutralMode.Off)
                {
                    float confidence=1;
                    for(int j=23;j<=28;j++) confidence=Mathf.Min(confidence,Weight(s,j));
                    support=stance.Update((Point(s,11)+Point(s,12))*.5f,Point(s,23),Point(s,24),
                        Point(s,25),Point(s,26),Point(s,27),Point(s,28),confidence,s.ms);
                }
                width.Observe(sh.magnitude,Mathf.Min(Weight(s,11),Weight(s,12)),s.ms);
                float span=width.Update(s.ms);
                float? facing=null;
                if(body) facing=torso.Update(Point(s,11),Point(s,12),Point(s,23),Point(s,24),
                    Mathf.Min(Mathf.Min(Weight(s,11),Weight(s,12)),Mathf.Min(Weight(s,23),Weight(s,24))),s.ms);
                float height=0;
                if(useMakeHuman || online)
                {
                    float torsoWeight=Mathf.Min(Mathf.Min(Weight(s,11),Weight(s,12)),Mathf.Min(Weight(s,23),Weight(s,24)));
                    float axis=.5f*(Point(s,11)+Point(s,12)-Point(s,23)-Point(s,24)).magnitude;
                    height=projection.Update(torsoWeight>=.5f ? axis : 0,ProjectedLeg(s,23),ProjectedLeg(s,24),s.ms);
                }
                if(useMakeHuman)
                {
                    lengths[0]=height*StandardBodyProfile.UpperArm;
                    lengths[1]=height*StandardBodyProfile.Forearm;
                    lengths[2]=height*StandardBodyProfile.Thigh;
                    lengths[3]=height*StandardBodyProfile.Shin;
                }
                else if(online && height>.01f)
                    for(int k=0;k<4;k++)
                    {
                        int start=Root(k&2)+2*(k%2);
                        for(int i=start;i<=start+1;i++)
                            bones[k].Observe(Vector2.Distance(Point(s,i),Point(s,i+2))/height,
                                Mathf.Min(Weight(s,i),Weight(s,i+2)),s.ms);
                        lengths[k]=height*bones[k].Update(s.ms);
                    }
                else if(online) return;
                if(reference!=NeutralMode.Off)
                {
                    // Short gaps leave the acquired proportions intact.
                    neutral.Update(s.image,s.world,s.reliability,(float)s.width/s.height,support,height,s.ms);
                    result[f,0].pitch=neutral.Pitch;
                    result[f,0].ready=neutral.Ready;
                }
                for(int k=0;k<4;k++)
                {
                    int i=Root(k);
                    float a=lengths[k&2], b=lengths[(k&2)+1];
                    if(a<.01f || b<.01f || Weight(s,i)<.15f) continue;
                    float wm=Weight(s,i+2), we=Weight(s,i+4);
                    result[f,k].baseLength=useMakeHuman && k<2
                        ? height*(StandardBodyProfile.UpperArm+StandardBodyProfile.Forearm) : a+b;
                    var origin=new Vector2(.5f*s.width/s.height,-.5f);
                    var center=Point(s,i)-origin;
                    Vector2 target=Point(s,i+4)-origin;
                    var side=offscreen ? exits[k].Update(target,2*origin.x,we,s.ms,out target) : Vector2.zero;
                    bool outside=result[f,k].outside=side!=Vector2.zero;
                    if (!outside && k<2 && (report.Overlap & (1u<<(i+4)))!=0 && f>0 && !report.TrackBreak &&
                        s.ms-clip[f-1].ms<=120 && result[f-1,k].Valid && !result[f-1,k].held)
                    {
                        // Do not teach the temporal solver a duplicated arm.
                        result[f,k].held=true;
                        result[f,k].raw=Vector3.Angle(s.world[i]-s.world[i+2],s.world[i+4]-s.world[i+2]);
                        result[f,k].xy=Rescale(result[f-1,k].xy,a,b);
                        result[f,k].assisted=Rescale(result[f-1,k].assisted,a,b);
                        continue;
                    }
                    if(wm+we<.1f && (!outside || wm<.05f)) continue;
                    xy[k] ??= new LimbSolver(a,b,k>=2);
                    z[k] ??= new LimbSolver(a,b,k>=2);
                    xy[k].SetLengths(a,b);
                    z[k].SetLengths(a,b);
                    Vector2 mid=Point(s,i+2)-Point(s,i), end=outside ? target-center : Point(s,i+4)-Point(s,i);
                    Vector3 upper=s.world[i+2]-s.world[i], lower=s.world[i+4]-s.world[i+2];
                    // 急な左右反転の初回だけ、直前の IK の骨方向を使う。観測の履歴には加えない。
                    // Borrow only the previous IK depth directions on swap onset.
                    // Keep the suspect sample out of the depth reliability history.
                    bool holdDepth=(report.AbruptSwaps & (k<2 ? 1 : 2))!=0 && !outside && f>0
                        && result[f-1,k].Valid && !result[f-1,k].held && !result[f-1,k].outside
                        && result[f-1,k].depthTrust>=.3f;
                    Vector2 hint;
                    float trust;
                    if(holdDepth)
                    {
                        var prior=result[f-1,k];
                        hint=new Vector2(prior.assisted.upper.normalized.z,prior.assisted.lower.normalized.z);
                        trust=prior.depthTrust;
                        result[f,k].depthHeld=true;
                    }
                    else
                    {
                        hint=new Vector2(upper.normalized.z,lower.normalized.z);
                        trust=adaptive ? quality[k].Update(upper,lower,Mathf.Min(Weight(s,i),Mathf.Min(wm,we)),s.ms) : 1;
                    }
                    if(balance)
                    {
                        var top=.5f*(Point(s,11)+Point(s,12));
                        var bottom=.5f*(Point(s,23)+Point(s,24));
                        var axis=top-bottom;
                        float along=Vector2.Dot(Point(s,i+4)-bottom,axis)/Mathf.Max(.001f,axis.sqrMagnitude);
                        bool overlaps=along>=0 && along<=1 && Vector2.Distance(Point(s,i+4),bottom+along*axis)<.5f*span;
                        if(overlaps && we<.65f) { we*=.25f; trust*=.25f; }
                    }
                    // Separate trial: a torso turn need not change the knee direction.
                    // Restrict the facing cue to arms and retain a single temporal path.
                    float? view = split && k>=2 ? null : facing;
                    if(recover)
                    {
                        if (recoveryX[k].Retry(facing.GetValueOrDefault(), s.ms)) xy[k]=new LimbSolver(a,b,k>=2);
                        if (recoveryZ[k].Retry(facing.GetValueOrDefault(), s.ms)) z[k]=new LimbSolver(a,b,k>=2);
                    }
                    float lens=camera.InverseFocal;
                    if(outside) { we=.65f; trust=0; }
                    float reach=0;
                    if(options.Reach && k<2 && span>.05f)
                    {
                        // Torso rotation foreshortens the shoulder line. Use the
                        // forward shoulder's change relative to its hip as a cue.
                        Vector2 delta=Point(s,i)-Point(s,i+12);
                        float turn=Mathf.Clamp01(1-sh.magnitude/span);
                        float twist=Mathf.Clamp01(Mathf.Abs(delta.x)/span);
                        float raised=Mathf.InverseLerp(-.5f,0,mid.y/a);
                        reach=.09f*raised*Mathf.Clamp01(2*turn+twist);
                        if (balance) reach*=Mathf.Clamp01(1.5f*(1-we)+.3f);
                    }
                    float lift=0;
                    if(options.Lift!=null && k>=2)
                    {
                        var up=(Point(s,11)+Point(s,12)-Point(s,23)-Point(s,24)).normalized;
                        lift=options.Lift(mid,end,up,a,b,facing.GetValueOrDefault());
                        reach=.12f*lift;
                    }
                    var xx=xy[k].Solve(mid,end,wm,we,s.ms,null,0,view,paths,center,lens,reach,lift,camera.Elevation,side);
                    result[f,k].depthTrust=trust;
                    var zz=z[k].Solve(mid,end,wm,we,s.ms,hint,trust,view,paths,center,lens,reach,lift,camera.Elevation,side);
                    if(holdDepth) z[k].DiscardDepthVelocity();
                    if(recover)
                    {
                        recoveryX[k].Observe(xx,k>=2);
                        recoveryZ[k].Observe(zz,k>=2);
                    }
                    float legSupport=support;
                    if(balance)
                    {
                        float agreement=Mathf.InverseLerp(.6f,.15f,Mathf.Abs(xx.Tip.z-zz.Tip.z)/(a+b));
                        float amount=agreement*Mathf.InverseLerp(60,18,Mathf.Abs(xx.Angle-zz.Angle));
                        if(k>=2 && trust>0)
                        {
                            // 正面の屈伸では XY だけだと膝が伸びて見える。脚ごとに直立補正も弱める。
                            // A squat can look straight in XY. Require foreshortening and
                            // opposing depth cues before overriding XY and relaxing stance.
                            float thighZ=hint.x, shinZ=hint.y;
                            if(thighZ*shinZ<0)
                            {
                                float opposing=Mathf.Min(Mathf.Abs(thighZ),Mathf.Abs(shinZ));
                                float projected=(mid.magnitude+(end-mid).magnitude)/(a+b);
                                float bend=Mathf.InverseLerp(.25f,.55f,opposing)
                                    *Mathf.InverseLerp(1f,.9f,projected)*Mathf.InverseLerp(.3f,.8f,trust);
                                amount=Mathf.Max(amount,bend);
                                legSupport*=1-bend;
                            }
                        }
                        zz.upper=Vector3.Slerp(xx.upper,zz.upper,amount);
                        zz.lower=Vector3.Slerp(xx.lower,zz.lower,amount);
                    }
                    if(balance)
                    {
                        if(holdDepth)
                        {
                            zz.upper=BlendDepth(zz.upper,hint.x);
                            zz.lower=BlendDepth(zz.lower,hint.y);
                        }
                        xx=mx[k].Update(xx,s.ms);
                        zz=mz[k].Update(zz,s.ms);
                        xx=Clamp(xx,k>=2);
                        zz=Clamp(zz,k>=2);
                    }
                    if(!outside && k<2 && reference==NeutralMode.Rest && neutral.Relaxed>0)
                    {
                        xx=StanceEstimate.Apply(xx,mid,end,neutral.Relaxed,camera.Elevation);
                        zz=StanceEstimate.Apply(zz,mid,end,neutral.Relaxed,camera.Elevation);
                        // Keep a relaxed-arm measurement out of the solver history.
                        // It cannot disambiguate a forward punch.
                        if (useMakeHuman)
                        {
                            float u=Mathf.Lerp(a,height*neutral.Upper,neutral.Relaxed);
                            float v=Mathf.Lerp(b,height*neutral.Lower,neutral.Relaxed);
                            xx.upper*=u/a;
                            zz.upper*=u/a;
                            xx.lower*=v/b;
                            zz.lower*=v/b;
                        }
                    }
                    if(!outside && standing && k>=2 && support>0)
                    {
                        result[f,k].stance=legSupport;
                        result[f,k].xyStance=support;
                        xx=StanceEstimate.Apply(xx,mid,end,support,camera.Elevation);
                        if(legSupport>0) zz=StanceEstimate.Apply(zz,mid,end,legSupport,camera.Elevation);
                    }
                    result[f,k].raw=180-Vector3.Angle(upper,lower);
                    result[f,k].xy=xx;
                    result[f,k].assisted=zz;
                }
            }
        }

        // 骨長と現在の画面上の向きを保ちながら、前回の奥行き方向を混ぜる。
        // Blend depth cosines while preserving bone length and the current XY bearing.
        static Vector3 BlendDepth(Vector3 bone,float previousZ)
        {
            var unit=bone.normalized;
            var bearing=new Vector2(unit.x,unit.y);
            if(bearing.sqrMagnitude<.0001f) return bone;
            float z=Mathf.Lerp(unit.z,previousZ,.65f);
            var xy=bearing.normalized*Mathf.Sqrt(Mathf.Max(0,1-z*z));
            return new Vector3(xy.x,xy.y,z)*bone.magnitude;
        }

        // 骨の向きを保ったまま指定の長さに合わせる。
        // Applies target lengths without changing segment directions.
        static LimbSolver.Result Rescale(LimbSolver.Result pose,float a,float b)
        {
            pose.upper=pose.upper.normalized*a;
            pose.lower=pose.lower.normalized*b;
            return pose;
        }

        // 腕と脚それぞれの上限に合わせて曲げ過ぎを抑える。
        // Caps flexion using separate arm and leg limits.
        static LimbSolver.Result Clamp(LimbSolver.Result r,bool leg)
        {
            float limit=leg ? 150 : 155;
            if (r.Angle<180-limit)
                r.lower = Vector3.RotateTowards(r.upper.normalized,r.lower.normalized,limit*Mathf.Deg2Rad,0)*r.lower.magnitude;
            return r;
        }

        // 元の配列を変更せず、指定された部位の左右の座標と観測情報を入れ替える。
        // Swaps selected left/right landmarks and observation data on copies of the input arrays.
        static LandmarkSample Relabel(LandmarkSample input,int flags)
        {
            var s=new LandmarkSample { width=input.width,height=input.height,ms=input.ms,
                image=(Vector3[])input.image.Clone(),world=(Vector3[])input.world.Clone(),
                visibility=(float[])input.visibility.Clone(),presence=(float[])input.presence?.Clone() };
            for(int i=11;i<33;i+=2)
            {
                if((flags & (i<23 ? 1:2))==0) continue;
                (s.image[i],s.image[i+1])=(s.image[i+1],s.image[i]);
                (s.world[i],s.world[i+1])=(s.world[i+1],s.world[i]);
                (s.visibility[i],s.visibility[i+1])=(s.visibility[i+1],s.visibility[i]);
                if(s.presence!=null) (s.presence[i],s.presence[i+1])=(s.presence[i+1],s.presence[i]);
            }
            return s;
        }

    }
}
