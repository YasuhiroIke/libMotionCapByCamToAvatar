using System.Collections.Generic;
using LibMotionCap;
using Estimate = LibMotionCap.LimbPipeline.Estimate;
using UnityEngine;

// PoseLab replay modes and frame selection. LimbPipeline also serves live input.
public sealed class LimbComparison
{
    public enum Reference { Off, Rest, Pitch }
    public enum Mode { Original, Facing, Paths, AdaptiveZ, Online, Combined, Split, Recover, Chain, Rays, Balance, Kinetic, Filtered }
    public static readonly string[] Names = { "L elbow", "R elbow", "L knee", "R knee" };
    /// <summary>
    /// 四肢の番号を、対応する肩または股関節の点番号に変換する。
    /// <para>Maps a limb index to its shoulder or hip landmark.</para>
    /// </summary>
    public static int Root(int limb) => LimbPipeline.Root(limb);
    public PoseCamera Camera { get; }
    public bool Lookahead { get; }
    readonly Estimate[,] estimates;
    readonly IReadOnlyList<PoseSample> samples;
    readonly int[] sourceFrames;
    /// <summary>
    /// 間引き後の表示に使う元の録画フレーム番号を返す。
    /// <para>Returns the recording frame selected after input downsampling.</para>
    /// </summary>
    public int SourceFrame(int frame) => sourceFrames == null ? frame : sourceFrames[frame];
    /// <summary>
    /// 表示フレームに割り当てた入力サンプルを返す。
    /// <para>Returns the input sample assigned to a display frame.</para>
    /// </summary>
    public PoseSample Sample(int frame) => samples[SourceFrame(frame)];
    // The second endpoint is the previous sample in causal mode. The weight
    // of that older pose decays as the display catches up to the latest input.
    /// <summary>
    /// 補間相手とその重みを求める。先読みなしでは前の入力を使い、最新の姿勢へ追いつくにつれて重みを下げる。
    /// <para>Finds the other sample and its weight. Without lookahead, the previous sample fades as the display catches up.</para>
    /// </summary>
    public bool Interpolation(int frame,double ms,out int next,out float blend,bool quick=false)
    {
        int start=SourceFrame(frame);
        if(!Lookahead)
        {
            next=start-1;
            blend=0;
            if(next<0 || estimates[frame,0].quality.TrackBreak) return false;
            next=SourceFrame(next);
            long interval=samples[start].ms-samples[next].ms;
            if(interval<=0 || interval>230) return false;
            for(int k=0;k<4;k++)
                if(!estimates[frame,k].Valid || !estimates[next,k].Valid) return false;
            float age=(float)(ms-samples[start].ms);
            float window=quick ? Mathf.Min(75f,.65f*interval) : Mathf.Min(110f,.8f*interval);
            blend=(quick ? .68f : .85f)*Mathf.Clamp01(1-age/window);
            return blend>0;
        }
        next=frame+1;
        blend=0;
        if(ms<=samples[start].ms) return false;
        while(next<samples.Count && SourceFrame(next)==start) next++;
        if(next>=samples.Count || estimates[next,0].quality.TrackBreak) return false;
        long dt=Sample(next).ms-samples[start].ms;
        if(dt<=0 || dt>230) return false;
        for(int k=0;k<4;k++)
            if(!estimates[frame,k].Valid || !estimates[next,k].Valid) return false;
        blend=Mathf.Clamp01((float)((ms-samples[start].ms)/dt));
        return true;
    }
    public Estimate this[int frame, int limb] => estimates[frame,limb];

    /// <summary>
    /// 録画を指定の入力頻度と補正設定で処理し、フレームごとの比較結果を準備する。
    /// <para>Prepares per-frame comparisons at the requested input rate and correction settings.</para>
    /// </summary>
    public LimbComparison(IReadOnlyList<PoseSample> clip, Mode mode = Mode.Original, int fps = 0, bool standing = false,
        bool useMakeHuman = false, Reference reference = Reference.Off, bool detectHandOverlap = false,
        PoseCamera camera=default, bool offscreen=false, bool? correctSides=null,bool lookahead=true)
    {
        Lookahead=lookahead;
        Camera=mode==Mode.Rays && camera.InverseFocal==0 ? new PoseCamera(53.130102f,0) : camera;
        samples = clip;
        if (fps==0)
        {
            estimates = Fit(clip,mode,standing,useMakeHuman,reference,detectHandOverlap,Camera,offscreen,correctSides,lookahead);
            return;
        }
        estimates = new Estimate[clip.Count,4];
        sourceFrames = new int[clip.Count];
        var indices = new List<int>();
        var sampled = new List<PoseSample>();
        long slot = -1;
        for (int i=0; i<clip.Count; i++)
        {
            var s=clip[i];
            long bucket = s.ms*fps/1000;
            if (bucket == slot) continue;
            slot = bucket;
            sampled.Add(s);
            indices.Add(i);
        }
        var fits = Fit(sampled,mode,standing,useMakeHuman,reference,detectHandOverlap,Camera,offscreen,correctSides,lookahead);
        int at = 0;
        for (int f=0; f<clip.Count; f++)
        {
            if (at+1<indices.Count && f>=indices[at+1]) at++;
            sourceFrames[f]=indices[at];
            for (int k=0;k<4;k++) estimates[f,k]=fits[at,k];
        }
    }

    // 四肢ごとに履歴を管理しながら、同じ観測から XY 単独と Z 補助ありの解を求める。
    // Tracks each limb over time and solves the same observations with and without depth hints.
    static Estimate[,] Fit(IReadOnlyList<PoseSample> clip, Mode mode, bool standing, bool useMakeHuman, Reference reference, bool detectHandOverlap, PoseCamera camera, bool offscreen, bool? correctSides,bool lookahead)
    {
        var result=new Estimate[clip.Count,4];
        bool balance=mode==Mode.Balance || mode==Mode.Kinetic || mode==Mode.Filtered;
        bool recover=mode==Mode.Recover || balance;
        bool split=recover || mode==Mode.Split || mode==Mode.Rays || mode==Mode.Chain;
        var options=new LimbPipeline.Options {
            Filtered=mode==Mode.Filtered, Balance=balance, Recover=recover, Split=split,
            Online=!lookahead || mode==Mode.Online || mode==Mode.Combined || split,
            Paths=mode==Mode.Paths || mode==Mode.Combined,
            Adaptive=mode==Mode.AdaptiveZ || mode==Mode.Combined || split,
            Facing=mode==Mode.Facing || mode==Mode.Combined || split,
            Reach=mode==Mode.Chain || balance, CorrectJumps=true, HoldCollapsedPose=true
        };
        if(mode==Mode.Kinetic) options.Lift=Lift;
        var step=LimbPipeline.CreateStep(clip,result,options,standing,useMakeHuman,
            (NeutralMode)reference,detectHandOverlap,camera,offscreen,correctSides,lookahead);
        for(int f=0;f<clip.Count;f++) step(f);
        return result;
    }

    internal Estimate[,] Results => estimates;

    static float Lift(Vector2 mid, Vector2 end, Vector2 up, float a, float b, float facing)
    {
        float raised=Mathf.InverseLerp(-.55f,.05f,Vector2.Dot(mid,up)/a);
        float high=Mathf.InverseLerp(-.45f,0,Vector2.Dot(end,up)/(a+b));
        return raised*high*Mathf.InverseLerp(.4f,.85f,facing);
    }
}
