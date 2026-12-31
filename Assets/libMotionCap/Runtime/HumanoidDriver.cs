using System;
using UnityEngine;
using B=UnityEngine.HumanBodyBones;

namespace LibMotionCap
{
    [Serializable]
    public struct HumanoidDriverSettings
    {
        public bool FootLock, AlignFloor, ApplyRootMotion, ApplyPosition;
        public float AvatarHeight, FloorHeight;
        public static HumanoidDriverSettings Default => new HumanoidDriverSettings {
            FootLock=true, AlignFloor=true, ApplyRootMotion=true, ApplyPosition=true
        };
    }

    /// <summary>
    /// 受信側の骨長を維持して姿勢を適用する。Animator と Avatar は破棄しない。
    /// <para>Applies poses in target proportions without taking ownership of the rig.</para>
    /// </summary>
    public sealed class HumanoidDriver : IDisposable
    {
        readonly Transform basis;
        readonly Transform[] bones;
        readonly HumanPoseHandler receiver;
        readonly Quaternion[] from=new Quaternion[(int)B.LastBone];
        readonly FootPlant leftPlant=new FootPlant(),rightPlant=new FootPlant();
        readonly HumanoidDriverSettings settings;
        readonly float LegLength, height, sole, hipHeight;
        readonly struct Contact
        {
            public readonly FootPlant.Target left,right;
            public readonly Vector2 shift;
            public Contact(FootPlant.Target l,FootPlant.Target r,Vector2 s){left=l;right=r;shift=s;}
        }
        Contact current,previous;
        long last=-1;
        MotionSolver stream;
        int generation;
        RootMotionMode mode;
        bool disposed;
        public bool FootLock { get; set; }
        public Vector3 RootOffset { get; private set; }
        public float LeftWeight { get; private set; }
        public float RightWeight { get; private set; }
        Transform Bone(B id) => bones[(int)id];

        public HumanoidDriver(Animator animator) : this(animator,HumanoidDriverSettings.Default) { }
        public HumanoidDriver(Animator animator,HumanoidDriverSettings settings)
            : this(animator ? animator.avatar : null, animator ? animator.transform : null,Map(animator),settings) { }

        static Transform[] Map(Animator animator)
        {
            if(!animator || !animator.isHuman || !animator.avatar || !animator.avatar.isValid)
                throw new ArgumentException("A valid Humanoid Animator is required.",nameof(animator));
            var map=new Transform[(int)B.LastBone];
            for(int i=0;i<map.Length;i++) map[i]=animator.GetBoneTransform((B)i);
            return map;
        }

        // Animator を持たない生成リグにも対応。高さと長さはワールド単位。
        // Generated rigs may supply their own map and dimensions in world units.
        public HumanoidDriver(Avatar avatar,Transform root,Transform[] map,HumanoidDriverSettings settings,
            float legLength=0,float? footHeight=null,float? pelvisHeight=null)
        {
            if(!avatar || !avatar.isValid || !avatar.isHuman || !root || map==null || map.Length<(int)B.LastBone)
                throw new ArgumentException("Invalid Humanoid rig.");
            basis=root;
            bones=map;
            this.settings=settings;
            FootLock=settings.FootLock;
            var knee=Bone(B.LeftLowerLeg);
            var foot=Bone(B.LeftFoot);
            LegLength=legLength>0 ? legLength : Vector3.Distance(Bone(B.LeftUpperLeg).position,knee.position)+
                Vector3.Distance(knee.position,foot.position);
            height=settings.AvatarHeight>0 ? settings.AvatarHeight : LegLength/(StandardBodyProfile.Thigh+StandardBodyProfile.Shin);
            hipHeight=pelvisHeight ?? (Bone(B.Hips).position.y-basis.position.y);
            sole=footHeight ?? Mathf.Max(0,Mathf.Min(foot.position.y,Bone(B.RightFoot).position.y)-basis.position.y);
            receiver=new HumanPoseHandler(avatar,root);
        }

        public void Reset()
        {
            last=-1;
            leftPlant.Reset();
            rightPlant.Reset();
            current=previous=default;
            LeftWeight=RightWeight=0;
            RootOffset=default;
            stream=null;
        }

        // 描画間の補間は当該リグのローカル回転で行う。
        // Blend local rotations on this rig rather than blending landmark positions.
        public bool Apply(MotionSolver solver,double timestampMs)
        {
            if(solver==null) throw new ArgumentNullException(nameof(solver));
        if(!solver.CanDisplay)
        {
            Reset();
            if(settings.ApplyRootMotion) RootOffset=solver.ObservedRootOffset*height;
            return false;
        }
            if(stream!=solver || generation!=solver.Generation || mode!=solver.Current.RootMode)
            {
                Reset();
                stream=solver;
                generation=solver.Generation;
            }
            return Render(solver.Current,solver.Previous,solver.Weight(timestampMs));
        }

        public bool Apply(in MotionPose pose)
        {
            if(stream!=null || mode!=pose.RootMode || last>pose.TimestampMs) Reset();
            return Render(pose,default,0);
        }

        bool Render(MotionPose pose,MotionPose older,float t)
        {
            if(disposed) throw new ObjectDisposedException(nameof(HumanoidDriver));
            if(pose.HumanPose.muscles?.Length!=HumanTrait.MuscleCount) return false;
            var hips=Bone(B.Hips);
            var original=hips.position;
            mode=pose.RootMode;
            RootOffset=settings.ApplyRootMotion ? pose.RootOffset*height : default;
            receiver.SetHumanPose(ref pose.HumanPose);
            Anchor();
            bool plant=FootLock && settings.ApplyPosition;
            if(plant && last!=pose.TimestampMs) Observe(pose);
            if(!plant && last>=0)
            {
                last=-1;
                leftPlant.Reset();
                rightPlant.Reset();
                current=previous=default;
            }
            if(t>0)
            {
                for(int i=0;i<bones.Length;i++) if(bones[i]) from[i]=bones[i].localRotation;
                receiver.SetHumanPose(ref older.HumanPose);
                for(int i=0;i<bones.Length;i++)
                    if(bones[i]) bones[i].localRotation=Quaternion.Slerp(from[i],bones[i].localRotation,t);
                Anchor();
                if(settings.ApplyRootMotion && pose.RootReady && older.RootReady)
                    RootOffset=Vector3.Lerp(RootOffset,older.RootOffset*height,t);
            }
            LeftWeight=RightWeight=0;
            if(plant) Plant(FootPlant.Target.Blend(current.left,previous.left,t),
                FootPlant.Target.Blend(current.right,previous.right,t),Vector2.Lerp(current.shift,previous.shift,t));
            if(!settings.ApplyPosition) { hips.position=original; return true; }
            var position=hips.position;
            if(settings.ApplyRootMotion && pose.RootReady && mode==RootMotionMode.Full)
                position.y=basis.position.y+hipHeight+settings.FloorHeight;
            hips.position=position+basis.rotation*RootOffset;
            return true;
        }

        void Anchor()
        {
            if(!settings.ApplyPosition) return;
            var hips=Bone(B.Hips);
            var origin=basis.position;
            hips.position=new Vector3(origin.x,hips.position.y,origin.z);
            AlignHeight();
        }

        void AlignHeight()
        {
            if(!settings.AlignFloor) return;
            float dy=basis.position.y+settings.FloorHeight+sole-Mathf.Min(Bone(B.LeftFoot).position.y,Bone(B.RightFoot).position.y);
            Bone(B.Hips).position+=Vector3.up*dy;
        }

        Vector2 Horizontal(B id)
        {
            var v=Quaternion.Inverse(basis.rotation)*(Bone(id).position-basis.position)+RootOffset;
            return new Vector2(v.x,v.z);
        }

        // 同じ入力を複数回表示しても接地判定は一度だけ行う。
        // Consume contact evidence once per source timestamp.
        void Observe(MotionPose pose)
        {
            var f=pose.Feet;
            if(pose.Quality.TrackBreak) { leftPlant.Reset();rightPlant.Reset(); }
            previous=current;
            var left=leftPlant.Observe(pose.TimestampMs,f.Left,f.Scale,f.Left.y-f.Right.y,Horizontal(B.LeftFoot),LegLength,f.LeftVisible);
            var right=rightPlant.Observe(pose.TimestampMs,f.Right,f.Scale,f.Right.y-f.Left.y,Horizontal(B.RightFoot),LegLength,f.RightVisible);
            var delta=(left.point-Horizontal(B.LeftFoot))*left.weight+(right.point-Horizontal(B.RightFoot))*right.weight;
            delta=Vector2.ClampMagnitude(delta/Mathf.Max(1,left.weight+right.weight),.13f*LegLength);
            if(last>=0 && f.Change==PoseHistory.Break.Motion) delta=previous.shift;
            else if(last>=0 && !pose.Quality.TrackBreak)
            {
                float dt=(pose.TimestampMs-last)*.001f;
                delta=Vector2.MoveTowards(previous.shift,Vector2.Lerp(previous.shift,delta,1-Mathf.Exp(-dt/.09f)),dt*.75f*LegLength);
            }
            current=new Contact(left,right,delta);
            last=pose.TimestampMs;
        }

        // 体の移動で吸収できなかった水平のずれを接地側の脚で補う。
        // Uses the planted leg to compensate for horizontal drift remaining after the body shift.
        void Plant(FootPlant.Target left,FootPlant.Target right,Vector2 delta)
        {
            LeftWeight=left.weight;
            RightWeight=right.weight;
            Bone(B.Hips).position+=basis.rotation*new Vector3(delta.x,0,delta.y);
            // Swing each planted leg toward the residual horizontal target, leaving
            // knee flexion, segment lengths, foot orientation and the free leg intact.
            void Aim(B thigh,B foot,FootPlant.Target contact)
            {
                if(contact.weight<=0) return;
                var top=Bone(thigh);
                var end=Bone(foot);
                Vector3 axis=Quaternion.Inverse(basis.rotation)*(end.position-top.position);
                float reach=axis.magnitude;
                if(axis.y>=0 || reach<.15f*LegLength) return;
                var xz=Vector2.ClampMagnitude(contact.point-Horizontal(thigh),.98f*reach);
                var goal=new Vector3(xz.x,-Mathf.Sqrt(Mathf.Max(0,reach*reach-xz.sqrMagnitude)),xz.y);
                var rotation=end.rotation;
                var change=Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(basis.rotation*axis,basis.rotation*goal),15);
                top.rotation=Quaternion.Slerp(Quaternion.identity,change,contact.weight)*top.rotation;
                end.rotation=rotation;
            }
            Aim(B.LeftUpperLeg,B.LeftFoot,left);
            Aim(B.RightUpperLeg,B.RightFoot,right);
            AlignHeight();
        }

        public void Dispose()
        {
            if(disposed) return;
            disposed=true;
            receiver.Dispose();
        }
    }
}
