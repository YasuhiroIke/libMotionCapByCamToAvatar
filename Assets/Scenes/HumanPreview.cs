using System;
using System.Collections.Generic;
using LibMotionCap;
using UnityEngine;
using B=UnityEngine.HumanBodyBones;
using Object=UnityEngine.Object;

// PoseLab-only test mannequin. Its skeleton is independent of the IK lengths.
public sealed class HumanPreview : IDisposable
{
    readonly Transform[] bones=new Transform[(int)B.LastBone];
    readonly Vector3[] input=new Vector3[33];
    readonly Quaternion[] from=new Quaternion[(int)B.LastBone];
    readonly PoseDirectionFilter filter=new PoseDirectionFilter();
    readonly BodyComparison history=new BodyComparison();
    readonly List<Vector3[]> filtered=new List<Vector3[]>();
    MotionSolver live;
    HumanoidDriver liveDriver;
    readonly HipMotion motion=new HipMotion();
    readonly TorsoMotion torsoMotion=new TorsoMotion();
    readonly List<(Vector3 offset,bool ready,float torsoX,bool torsoReady)> roots=new();
    LimbComparison rootClip;
    RootMotionMode contactMode;
    public RootMotionMode MotionMode { get; set; }
    public Vector3 RootOffset { get; private set; }
    public bool RootReady { get; private set; }
    readonly FootPlant leftPlant=new FootPlant(), rightPlant=new FootPlant();
    readonly PoseHistory contactHistory=new PoseHistory();
    readonly List<(FootPlant.Target left,FootPlant.Target right,Vector2 shift)> contacts=new List<(FootPlant.Target,FootPlant.Target,Vector2)>();
    LimbComparison contactClip;
    bool contactDepth,contactSmooth;
    readonly BodyComparison supportBody=new BodyComparison();
    public float LeftWeight { get; private set; }
    public float RightWeight { get; private set; }
    LimbComparison stream;
    bool useDepth;
    readonly List<Material> materials=new List<Material>();
    readonly GameObject stage, model;
    readonly Avatar rig;
    readonly HumanoidPoseSource encoder;
    readonly HumanPoseHandler receiver;
    readonly Camera front, side;
    readonly Mesh sphere;
    readonly Shader shader;
    HumanPose pose;
    public const int ModeCount=4;
    public static string ModeName(int mode) => mode switch {
        0 => "Off", 1 => "Standard", 2 => "SD", 3 => "SuperSD",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
    public int Mode { get; }
    public bool SD => Mode==2;
    bool SuperSD => Mode==3;
    float FootHeight => SuperSD ? .03f : SD ? .037f : .08f;
    float HipHeight => SuperSD ? .157f : SD ? .94f*.46f : .94f;
    public bool Visible { get; private set; }
    /// <summary>
    /// 正面または側面のプレビュー用テクスチャを返す。
    /// <para>Returns the front or side preview texture.</para>
    /// </summary>
    public RenderTexture View(bool profile) => (profile ? side : front).targetTexture;
    Transform Bone(B id) => bones[(int)id];

    // 小柄な体型のテスト用に、部位に応じて骨の相対位置を縮める。
    // Shortens local offsets by body part for the small avatar test.
    static Vector3 Short(B id,Vector3 v)
    {
        switch(id)
        {
            case B.Head: return new Vector3(0,.18f,0);
            case B.LeftShoulder: case B.RightShoulder:
                return Vector3.Scale(v,new Vector3(.9f,.64f,.64f));
            case B.LeftUpperArm: case B.RightUpperArm: return v*.85f;
            case B.LeftLowerArm: case B.RightLowerArm:
            case B.LeftHand: case B.RightHand: return v*.58f;
            case B.Spine: case B.Chest: case B.Neck: return v*.64f;
            default: return Vector3.Scale(v,new Vector3(.86f,.46f,.46f));
        }
    }

    // 身長72cm、頭部36cm。あごのすぐ下に頭の回転中心を置く。
    // 72 cm tall with a 36 cm head. Pivot near the base of the skull.
    static Vector3 Tiny(B id,Vector3 v)
    {
        float side=Mathf.Sign(v.x);
        switch(id)
        {
            case B.Hips: return Vector3.up*.157f;
            case B.Spine: return Vector3.up*.04f;
            case B.Chest: return Vector3.up*.056f;
            case B.Neck: return Vector3.up*.072f;
            case B.Head: return Vector3.up*.055f;
            case B.LeftShoulder: case B.RightShoulder: return new Vector3(side*.04f,.047f,0);
            case B.LeftUpperArm: case B.RightUpperArm: return Vector3.right*(side*.072f);
            case B.LeftLowerArm: case B.RightLowerArm: return Vector3.right*(side*.068f);
            case B.LeftHand: case B.RightHand: return Vector3.right*(side*.055f);
            case B.LeftUpperLeg: case B.RightUpperLeg: return new Vector3(side*.05f,-.007f,0);
            case B.LeftLowerLeg: case B.RightLowerLeg: return new Vector3(0,-.062f,.003f);
            case B.LeftFoot: case B.RightFoot: return new Vector3(0,-.058f,-.003f);
            default: return v;
        }
    }

    public HumanPreview(bool sd) : this(sd ? 2 : 1) { }

    public HumanPreview(int mode)
    {
        if(mode<=0 || mode>=ModeCount) throw new ArgumentOutOfRangeException(nameof(mode));
        Mode=mode;
        stage=new GameObject("PoseLab preview");
        try
        {
            encoder=new HumanoidPoseSource();
            model=new GameObject("Mannequin");
            model.transform.SetParent(stage.transform,false);
            Func<B,Vector3,Vector3> shape=SuperSD ? Tiny : SD ? Short : null;
            rig=HumanoidPoseSource.BuildRig(model.transform,bones,shape);
            receiver=new HumanPoseHandler(rig,model.transform);
            shader=Resources.Load<Shader>("PoseLabShell");
            if(!shader || !shader.isSupported) throw new InvalidOperationException("PoseLab shell shader unavailable");
            var primitive=GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere=primitive.GetComponent<MeshFilter>().sharedMesh;
            primitive.SetActive(false);
            Remove(primitive);
            Dress();
            front=MakeCamera(Vector3.forward);
            side=MakeCamera(Vector3.right);
            // Behind the PoseLab camera. No changes to scene layers or lighting.
            stage.transform.position=new Vector3(20,0,-50);
        }
        catch { Dispose(); throw; }
    }

    Camera MakeCamera(Vector3 direction)
    {
        var cam=new GameObject("Pose view").AddComponent<Camera>();
        cam.transform.SetParent(stage.transform,false);
        // Keep the viewport fixed across frames and bone-estimation modes.
        cam.transform.localPosition=direction*4+Vector3.up*(SuperSD ? .39f : SD ? .61f : 1.04f);
        cam.transform.forward=-direction;
        cam.orthographic=true;
        cam.orthographicSize=SuperSD ? .54f : SD ? .80f : 1.21f;
        cam.clearFlags=CameraClearFlags.SolidColor;
        cam.backgroundColor=new Color(.058f,.106f,.165f);
        cam.nearClipPlane=.1f;
        cam.farClipPlane=8;
        cam.allowHDR=false;
        cam.targetTexture=new RenderTexture(564,692,24);
        cam.enabled=false;
        return cam;
    }

    Material Paint(float r,float g,float b)
    {
        var m=new Material(shader) { color=new Color(r,g,b) };
        materials.Add(m);
        return m;
    }

    // 共通の球メッシュを指定の大きさに変形してボーンに取り付ける。
    // Scales the shared sphere mesh and attaches it to a bone.
    void Part(Transform parent,Material m,Vector3 center,Vector3 size)
    {
        var t=new GameObject("Shell",typeof(MeshFilter),typeof(MeshRenderer)).transform;
        t.SetParent(parent,false);
        t.localPosition=center;
        t.localScale=size;
        t.GetComponent<MeshFilter>().sharedMesh=sphere;
        t.GetComponent<MeshRenderer>().sharedMaterial=m;
    }

    // 各ボーンに表示用パーツを配置してマネキンの外形を作る。
    // Builds the mannequin silhouette from parts attached to the rig.
    void Dress()
    {
        var white=Paint(.82f,.91f,1);
        var dark=Paint(.10f,.18f,.27f);
        var cyan=Paint(.10f,.86f,.92f);
        var gold=Paint(1,.57f,.15f);
        var blue=Paint(.18f,.49f,.93f);
        float h=SuperSD ? .36f/.267f : SD ? 1.63f : 1;
        float w=SuperSD ? .54f : SD ? .86f : 1, y=SuperSD ? .32f : SD ? .64f : 1;
        void Shell(B id,Material m,float x,float a,float z,float dx,float dy,float dz)
        {
            if(SuperSD && id==B.Head)
            {
                a+=.16f-.052f*h;
                x*=1.23f;
                dx*=1.23f;
            }
            Part(Bone(id),m,new Vector3(x,a,z),new Vector3(dx,dy,dz));
        }
        Shell(B.Head,white,0,.052f*h,0,.219f*h,.267f*h,.233f*h);
        Shell(B.Head,dark,0,.061f*h,.069f*h,.210f*h,.132f*h,.125f*h);
        if(SuperSD) Shell(B.Neck,dark,0,.018f,0,.072f,.082f,.072f);
        else Shell(B.Neck,dark,0,.037f,0,.112f,.18f,.112f);
        Shell(B.Chest,blue,0,.084f*y,0,.38f*w,.315f*y,.232f*w);
        Shell(B.Chest,cyan,0,.12f*y,.108f*w,.112f*w,SuperSD ? .018f : .038f,SuperSD ? .012f : .023f);
        Shell(B.Spine,dark,0,.05f*y,0,.256f*w,.29f*y,.192f*w);
        Shell(B.Hips,blue,0,.004f,0,.343f*w,.216f*y,.212f*w);
        for(int i=0;i<2;i++)
        {
            bool left=i==0;
            int sign=left ? -1 : 1;
            Material accent=left ? cyan : gold;
            Shell(B.Head,cyan,sign*.043f*h,.06f*h,.125f*h,.024f*h,.049f*h,.018f*h);
            var arm=left ? B.LeftUpperArm : B.RightUpperArm;
            var elbow=left ? B.LeftLowerArm : B.RightLowerArm;
            var hand=left ? B.LeftHand : B.RightHand;
            var leg=left ? B.LeftUpperLeg : B.RightUpperLeg;
            var knee=left ? B.LeftLowerLeg : B.RightLowerLeg;
            var foot=left ? B.LeftFoot : B.RightFoot;
            void Link(B parent,B child,Material m,float d,bool horizontal)
            {
                var v=Bone(child).localPosition;
                float length=v.magnitude+(SuperSD ? .021f : .032f);
                Part(Bone(parent),m,v*.49f,horizontal ? new Vector3(length,d,d) : new Vector3(d,length,d));
            }
            if(SuperSD)
            {
                Shell(arm,accent,0,0,0,.071f,.071f,.071f);
                Link(arm,elbow,white,.057f,true);
                Shell(elbow,dark,0,0,0,.052f,.052f,.052f);
                Link(elbow,hand,white,.056f,true);
                Shell(hand,accent,sign*.019f,0,0,.072f,.062f,.066f);
                Link(leg,knee,white,.08f,false);
                Shell(knee,dark,0,0,0,.066f,.066f,.066f);
                Link(knee,foot,white,.067f,false);
                Shell(foot,accent,0,0,.019f,.083f,.06f,.116f);
                continue;
            }
            Shell(arm,accent,0,0,0,.135f,.135f,.135f);
            Link(arm,elbow,white,.109f,true);
            Shell(elbow,dark,0,0,0,.098f,.098f,.098f);
            Link(elbow,hand,white,.10f,true);
            Shell(hand,accent,sign*.045f,0,0,.142f,.099f,.109f);
            Link(leg,knee,white,.15f,false);
            Shell(knee,dark,0,0,0,.13f,.13f,.13f);
            Link(knee,foot,white,.123f,false);
            Shell(foot,accent,0,SD ? .014f : -.018f,SD ? .032f : .054f,.127f,.115f,SD ? .185f : .249f);
        }
        float floor=SuperSD ? .49f : SD ? .76f : 1.16f;
        Part(stage.transform,dark,Vector3.down*.012f,new Vector3(floor,.024f,floor));
    }

    /// <summary>
    /// 表示リグ上の肘または膝の角度を度で求める。
    /// <para>Measures the displayed elbow or knee angle in degrees.</para>
    /// </summary>
    public float JointAngle(int index)
    {
        B joint=index switch {
            0 => B.LeftLowerArm, 1 => B.RightLowerArm,
            2 => B.LeftLowerLeg, _ => B.RightLowerLeg
        };
        B end=index switch {
            0 => B.LeftHand, 1 => B.RightHand,
            2 => B.LeftFoot, _ => B.RightFoot
        };
        var t=Bone(joint);
        return Vector3.Angle(t.parent.position-t.position,Bone(end).position-t.position);
    }

    // 比較用の33点を Unity のリグが使う軸の向きに変換する。
    // Converts the 33 comparison points to the Unity rig axes.
    static void Read(BodyComparison body,Vector3[] points)
    {
        for(int i=0;i<33;i++)
        {
            var v=body.OnView(i,true);
            points[i]=new Vector3(-v.x,v.y,-v.z);
        }
    }

    // Process every source sample once, even if playback skips frames. Seeking
    // backwards reuses the same results and never learns from paused redraws.
    /// <summary>
    /// 指定フレームまでの履歴で平滑化した姿勢を表示する。
    /// <para>Displays the pose smoothed through the requested frame.</para>
    /// </summary>
    public void UpdateFiltered(LimbComparison comparison,int frame,bool assisted)
        => Display(Filtered(comparison,frame,assisted));

    // 時系列順にフィルターを進め、シーク時に再利用できるよう各フレームの結果を保存する。
    // Runs the filter in timestamp order and caches results for seeking.
    Vector3[] Filtered(LimbComparison comparison,int frame,bool assisted)
    {
        if(stream!=comparison || assisted!=useDepth)
        {
            stream=comparison;
            useDepth=assisted;
            filtered.Clear();
            filter.Reset();
        }
        while(filtered.Count<=frame)
        {
            int f=filtered.Count;
            if(f>0 && comparison.SourceFrame(f)==comparison.SourceFrame(f-1))
            {
                filtered.Add(filtered[f-1]);
                continue;
            }
            history.Update(comparison,f,assisted,false);
            if(!history.Detected || history.Count!=4)
            {
                filter.Reset();
                filtered.Add(null);
                continue;
            }
            if(comparison[f,0].quality.TrackBreak) filter.Reset();
            var points=new Vector3[33];
            Read(history,points);
            filter.Apply(points,comparison.Sample(f).ms);
            filtered.Add(points);
        }
        return filtered[frame];
    }

    internal bool NeutralReady => live?.NeutralReady==true;

    // リセットやカメラ切替後は古い姿勢・接地位置を引き継がない。
    // Drop the old pose and foot anchors on reset or camera changes.
    internal void ResetLive()
    {
        live?.Dispose();
        live=null;
        liveDriver?.Reset();
        rootClip=null;
        roots.Clear();
        RootOffset=default;
        RootReady=false;
        stream=contactClip=null;
        filtered.Clear();
        contacts.Clear();
        filter.Reset();
        leftPlant.Reset();
        rightPlant.Reset();
        LeftWeight=RightWeight=0;
        Display(null);
    }

    // 新規入力に対する姿勢推定のみ。 / Time spent solving the latest input.
    internal double LastSolveSeconds { get; private set; }

    // 新しい画像がない描画フレームでは、直近の入力までの補間だけを進める。
    // A null sample advances the display clock without feeding the solver again.
    internal void LiveCamera(PoseFrame? sample,double now,PoseCamera camera,bool smooth,
        bool plant,bool blend,bool quick)
    {
        LastSolveSeconds=0;
        if(live!=null && (live.Settings.Camera.InverseFocal!=camera.InverseFocal ||
            live.Settings.Camera.Elevation!=camera.Elevation)) ResetLive();
        if(live==null)
        {
            if(sample==null) return;
            var settings=MotionSettings.Default;
            settings.Camera=camera;
            settings.Perspective=camera.InverseFocal!=0;
            settings.Smoothing=smooth;
            settings.HoldMissingMs=0; // PoseLab hides missing detections immediately.
            settings.LostAfterMs=2000;
            live=new MotionSolver(settings);
            liveDriver ??= new HumanoidDriver(rig,model.transform,bones,HumanoidDriverSettings.Default,
                LegLength,FootHeight,HipHeight);
        }
        live.RootMotion=MotionMode;
        live.Smoothing=smooth;
        live.Interpolation=!blend ? InterpolationMode.None : quick ? InterpolationMode.Quick : InterpolationMode.Smooth;
        liveDriver.FootLock=plant;
        if(sample!=null)
        {
            double start=Time.realtimeSinceStartupAsDouble;
            live.Push(sample.Value);
            LastSolveSeconds=Time.realtimeSinceStartupAsDouble-start;
        }
        if(!sample.HasValue) live.Tick((long)now);
        Visible=liveDriver.Apply(live,now);
        RootOffset=liveDriver.RootOffset;
        RootReady=live.Tracking.RootReady;
        LeftWeight=liveDriver.LeftWeight;
        RightWeight=liveDriver.RightWeight;
        front.enabled=side.enabled=Visible;
    }

    // 腰の移動を入力ごとに一度だけ計算。表示モードを変えても原点を維持する。
    // Cache each hip observation once, keeping the same origin across mode changes.
    void PrepareRoots(LimbComparison clip,int stop)
    {
        if(rootClip!=clip)
        {
            rootClip=clip;
            roots.Clear();
            motion.Reset();
            torsoMotion.Reset();
        }
        while(roots.Count<=stop)
        {
            int f=roots.Count;
            var s=clip.Sample(f);
            if(f>0 && clip.SourceFrame(f)==clip.SourceFrame(f-1)) roots.Add(roots[f-1]);
            else if(!s.detected) roots.Add(default);
            else
            {
                var v=motion.Update(s.image,s.width,s.height,s.ms,clip.Camera);
                float x=torsoMotion.Update(s.image,s.visibility,s.width,s.height,s.ms);
                float scale=LegLength/(StandardBodyProfile.Thigh+StandardBodyProfile.Shin);
                // 正面カメラは -Z 向き。 / The front preview camera looks down -Z.
                roots.Add((new Vector3(-v.x,v.y,v.z)*scale,motion.Ready,-x*scale,torsoMotion.Ready));
            }
        }
    }

    // 表示と接地補正は同じ移動基準を使う。 / Share the selected origin with foot anchoring.
    (Vector3 offset,bool ready) RootAt(int frame)
    {
        var r=roots[frame];
        return MotionMode==RootMotionMode.TorsoX
            ? (new Vector3(r.torsoX,0,0),r.torsoReady) : (r.offset,r.ready);
    }

    /// <summary>
    /// 表示時刻に合わせて姿勢を選び、設定に応じて平滑化、補間、接地補正を適用する。
    /// <para>Selects a pose at playback time and applies the requested smoothing, interpolation and foot anchoring.</para>
    /// </summary>
    public void Playback(BodyComparison body,LimbComparison comparison,int frame,double ms,
        bool assisted,bool smooth,bool interpolate,bool plant=false,bool quick=false)
    {
        LeftWeight=RightWeight=0;
        int next=frame;
        float t=0;
        bool between=interpolate && comparison.Interpolation(frame,ms,out next,out t,quick);
        int stop=between ? Mathf.Max(frame,next) : frame;
        PrepareRoots(comparison,stop);
        if(plant)
        {
            PrepareContacts(comparison,stop,assisted,smooth);
        }
        var root=RootAt(frame);
        RootReady=root.ready;
        var offset=root.offset;
        if(between && RootReady && RootAt(next).ready) offset=Vector3.Lerp(offset,RootAt(next).offset,t);
        RootOffset=HipMotion.Select(offset,MotionMode);
        Present(body,comparison,frame,assisted,smooth,between,next,t);
        if(!Visible) return;
        if(plant) ApplyContacts(frame,between,next,t);
        var hips=Bone(B.Hips);
        var position=hips.position;
        // Full では床合わせの上下動を重ねない。 / Replace floor alignment to avoid double vertical travel.
        if(RootReady && MotionMode==RootMotionMode.Full) position.y=model.transform.position.y+HipHeight;
        hips.position=position+RootOffset;
    }

    void ApplyContacts(int frame,bool between,int next,float t)
    {
        var pair=contacts[frame];
        if(between)
        {
            pair.left=FootPlant.Target.Blend(pair.left,contacts[next].left,t);
            pair.right=FootPlant.Target.Blend(pair.right,contacts[next].right,t);
            pair.shift=Vector2.Lerp(pair.shift,contacts[next].shift,t);
        }
        Plant(pair.left,pair.right,pair.shift);
    }

    // 受け側のリグ上で関節回転を補間し、アバター固有の骨長を保つ。
    // Interpolates rotations on the receiving rig to preserve its proportions.
    void Present(BodyComparison body,LimbComparison comparison,int frame,
        bool assisted,bool smooth,bool between,int next,float t)
    {
        if(smooth) UpdateFiltered(comparison,frame,assisted);
        else Update(body);
        if(!Visible || !between) return;

        // Interpolate rotations on the receiving rig, retaining its proportions.
        Vector3[] target;
        if(smooth) target=Filtered(comparison,next,assisted);
        else
        {
            history.Update(comparison,next,assisted,false);
            Read(history,input);
            target=input;
        }
        if(target==null || !encoder.TryGetPose(target,ref pose)) return;
        for(int i=0;i<bones.Length;i++) if(bones[i]) from[i]=bones[i].localRotation;
        receiver.SetHumanPose(ref pose);
        for(int i=0;i<bones.Length;i++)
            if(bones[i]) bones[i].localRotation=Quaternion.Slerp(from[i],bones[i].localRotation,t);
        Anchor();
    }

    Vector2 Horizontal(B id)
    {
        // 接地目標は移動後の座標に置く。 / Anchor feet in translated stage space.
        var v=Bone(id).position-model.transform.position+RootOffset;
        return new Vector2(v.x,v.z);
    }

    float LegLength => SuperSD ? .12f : SD ? .385f : .835f;

    // 指定フレームまでの左右の接地位置と体の移動量を時系列順に計算する。
    // Computes foot anchors and body offsets in order through the requested frame.
    void PrepareContacts(LimbComparison clip,int stop,bool assisted,bool smooth)
    {
        if(contactClip!=clip || contactDepth!=assisted || contactSmooth!=smooth || contactMode!=MotionMode)
        {
            contactMode=MotionMode;
            contactClip=clip;
            contactDepth=assisted;
            contactSmooth=smooth;
            contacts.Clear();
            leftPlant.Reset();
            rightPlant.Reset();
        }
        while(contacts.Count<=stop)
        {
            int f=contacts.Count;
            if(f>0 && clip.SourceFrame(f)==clip.SourceFrame(f-1))
            {
                contacts.Add(contacts[f-1]);
                continue;
            }
            supportBody.Update(clip,f,assisted,false);
            var s=clip.Sample(f);
            var change=s.detected ? contactHistory.Update(s.image,s.width,s.height,s.ms,f==0) : PoseHistory.Break.Subject;
            if(!supportBody.Detected || supportBody.Count!=4 || clip[f,0].quality.TrackBreak)
            {
                leftPlant.Reset();
                rightPlant.Reset();
            }
            if(!supportBody.Detected || supportBody.Count!=4)
            {
                contacts.Add(default);
                continue;
            }
            if(smooth) UpdateFiltered(clip,f,assisted);
            else Update(supportBody);
            if(!Visible) { contacts.Add(default); continue; }
            RootOffset=HipMotion.Select(RootAt(f).offset,MotionMode);
            var raw=supportBody.Raw;
            float scale=((Vector2)(raw[11]+raw[12]-raw[23]-raw[24])).magnitude*.5f;
            FootPlant.Target Observe(FootPlant state,int i,B id)
            {
                var ankle=raw[i];
                bool observed=Mathf.Abs(ankle.x)<.5f*supportBody.Aspect && Mathf.Abs(ankle.y)<.5f &&
                    (supportBody.Visibility[i]<0 || supportBody.Visibility[i]>.15f);
                return state.Observe(s.ms,ankle,scale,ankle.y-raw[55-i].y,Horizontal(id),LegLength,observed);
            }
            var left=Observe(leftPlant,27,B.LeftFoot);
            var right=Observe(rightPlant,28,B.RightFoot);
            var delta=(left.point-Horizontal(B.LeftFoot))*left.weight+
                (right.point-Horizontal(B.RightFoot))*right.weight;
            delta=Vector2.ClampMagnitude(delta/Mathf.Max(1,left.weight+right.weight),.13f*LegLength);
            // At 5 Hz a single 240 ms interval can break interpolation.
            // Release both anchors but keep the displayed offset for this
            // sample so the next interval can ease it out without snapping.
            if(f>0 && change==PoseHistory.Break.Motion)
                delta=contacts[f-1].shift;
            else if(f>0 && !clip[f,0].quality.TrackBreak)
            {
                float dt=(s.ms-clip.Sample(f-1).ms)*.001f;
                var previous=contacts[f-1].shift;
                delta=Vector2.MoveTowards(previous,Vector2.Lerp(previous,delta,1-Mathf.Exp(-dt/.09f)),dt*.75f*LegLength);
            }
            contacts.Add((left,right,delta));
        }
    }

    // 体の移動で吸収できなかった水平のずれを接地側の脚で補う。
    // Uses the planted leg to compensate for horizontal drift remaining after the body shift.
    void Plant(FootPlant.Target left,FootPlant.Target right,Vector2 delta)
    {
        LeftWeight=left.weight;
        RightWeight=right.weight;
        Bone(B.Hips).position+=new Vector3(delta.x,0,delta.y);
        // Swing each planted leg toward the residual horizontal target, leaving
        // knee flexion, segment lengths, foot orientation and the free leg intact.
        void Aim(B thigh,B foot,FootPlant.Target contact)
        {
            if(contact.weight<=0) return;
            var top=Bone(thigh);
            var end=Bone(foot);
            Vector3 axis=end.position-top.position;
            float reach=axis.magnitude;
            if(axis.y>=0 || reach<.15f*LegLength) return;
            var xz=Vector2.ClampMagnitude(contact.point-Horizontal(thigh),.98f*reach);
            var goal=new Vector3(xz.x,-Mathf.Sqrt(Mathf.Max(0,reach*reach-xz.sqrMagnitude)),xz.y);
            var rotation=end.rotation;
            var change=Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(axis,goal),15);
            top.rotation=Quaternion.Slerp(Quaternion.identity,change,contact.weight)*top.rotation;
            end.rotation=rotation;
        }
        Aim(B.LeftUpperLeg,B.LeftFoot,left);
        Aim(B.RightUpperLeg,B.RightFoot,right);
        AlignHeight();
    }

    /// <summary>
    /// 四肢がそろった比較結果をリグに反映し、欠けていれば表示を隠す。
    /// <para>Displays a complete four-limb fit and hides the preview when it is incomplete.</para>
    /// </summary>
    public void Update(BodyComparison body)
    {
        bool valid=body.Detected && body.Count==4;
        if(valid) Read(body,input);
        Display(valid ? input : null);
    }

    void Display(Vector3[] points)
    {
        Visible=points!=null && encoder.TryGetPose(points,ref pose);
        if(Visible)
        {
            receiver.SetHumanPose(ref pose);
            Anchor();
        }
        front.enabled=side.enabled=Visible;
    }

    // 浮かせた足の相対的な高さを保ち、低い方の足を表示上の床に合わせる。
    // Aligns the lower foot with the preview floor while preserving relative lift.
    void Anchor()
    {
        // Anchor the lowest foot for the viewer only. Preserve relative leg lift.
        var hip=Bone(B.Hips).position;
        var center=model.transform.position;
        Bone(B.Hips).position=new Vector3(center.x,hip.y,center.z);
        AlignHeight();
    }

    void AlignHeight()
    {
        float dy=FootHeight-Mathf.Min(Bone(B.LeftFoot).position.y,Bone(B.RightFoot).position.y);
        Bone(B.Hips).position+=Vector3.up*dy;
    }

    static void Remove(Object obj)
    {
        if(!obj) return;
        if(Application.isPlaying) Object.Destroy(obj);
        else Object.DestroyImmediate(obj);
    }

    /// <summary>
    /// プレビュー用のリグ、描画素材、カメラのリソースを解放する。
    /// <para>Releases preview rig, material and camera resources.</para>
    /// </summary>
    public void Dispose()
    {
        void Release(Camera cam)
        {
            if(!cam) return;
            cam.enabled=false;
            var texture=cam.targetTexture;
            cam.targetTexture=null;
            Remove(texture);
        }
        Release(front);
        Release(side);
        liveDriver?.Dispose();
        live?.Dispose();
        receiver?.Dispose();
        encoder?.Dispose();
        Remove(stage);
        Remove(rig);
        foreach(var m in materials) Remove(m);
    }
}
