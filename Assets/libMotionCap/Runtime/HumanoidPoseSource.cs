using System;
using UnityEngine;
using B = UnityEngine.HumanBodyBones;

namespace LibMotionCap
{
    // An unrendered T-pose rig used only to encode directions into HumanPose.
    // The destination may have different bone lengths. No tracker or scene dependencies.
    public sealed class HumanoidPoseSource : IDisposable
    {
        readonly GameObject root;
        readonly Transform[] bones = new Transform[(int)B.LastBone];
        readonly Avatar avatar;
        readonly HumanPoseHandler handler;
        /// <summary>
        /// 方向を HumanPose に変換するため、描画しない基準リグを作る。
        /// <para>Creates a hidden reference rig for encoding directions as a HumanPose.</para>
        /// </summary>
        public HumanoidPoseSource()
        {
            root = new GameObject("Motion capture source");
            try
            {
                avatar = BuildRig(root.transform,bones);
                handler = new HumanPoseHandler(avatar,root.transform);
            }
            catch { Dispose(); throw; }
        }

        // Unity humanoid convention: +Y up, +Z forward, anatomical left is -X.
        /// <summary>
        /// 親の下に T ポーズのリグを作り、map に HumanBodyBones の番号で各ボーンを格納する。
        /// <para>Builds a T-pose rig under the parent and fills the map by HumanBodyBones index.</para>
        /// </summary>
        public static Avatar BuildRig(Transform parent, Transform[] map,
            Func<B,Vector3,Vector3> proportions=null)
        {
            var human = new HumanBone[19];
            var skeleton = new SkeletonBone[20];
            skeleton[0] = new SkeletonBone { name=parent.name, rotation=Quaternion.identity, scale=Vector3.one };
            int count=0;
            var names=HumanTrait.BoneName;
            void Add(B id,B owner,float x,float y,float z=0)
            {
                var t=new GameObject(id.ToString()).transform;
                t.SetParent(id==B.Hips ? parent : map[(int)owner],false);
                var offset=new Vector3(x,y,z);
                t.localPosition=proportions?.Invoke(id,offset) ?? offset;
                map[(int)id]=t;
                human[count++]=new HumanBone { boneName=t.name, humanName=names[(int)id],
                    limit=new HumanLimit { useDefaultValues=true } };
                skeleton[count]=new SkeletonBone { name=t.name, position=t.localPosition,
                    rotation=Quaternion.identity, scale=Vector3.one };
            }
            Add(B.Hips,B.Hips,0,.94f);
            Add(B.Spine,B.Hips,0,.13f);
            Add(B.Chest,B.Spine,0,.18f);
            Add(B.Neck,B.Chest,0,.23f);
            Add(B.Head,B.Neck,0,.105f);
            for(int i=0;i<2;i++)
            {
                bool left=i==0;
                float s=left ? -1 : 1;
                var shoulder=left ? B.LeftShoulder : B.RightShoulder;
                var arm=left ? B.LeftUpperArm : B.RightUpperArm;
                var elbow=left ? B.LeftLowerArm : B.RightLowerArm;
                var thigh=left ? B.LeftUpperLeg : B.RightUpperLeg;
                var knee=left ? B.LeftLowerLeg : B.RightLowerLeg;
                Add(shoulder,B.Chest,s*.065f,.165f);
                Add(arm,shoulder,s*.125f,0);
                Add(elbow,arm,s*.285f,0);
                Add(left ? B.LeftHand : B.RightHand,elbow,s*.25f,0);
                Add(thigh,B.Hips,s*.095f,-.025f);
                Add(knee,thigh,0,-.425f,.015f);
                Add(left ? B.LeftFoot : B.RightFoot,knee,0,-.41f,-.015f);
            }
            var rig=AvatarBuilder.BuildHumanAvatar(parent.gameObject,new HumanDescription {
                human=human,skeleton=skeleton,upperArmTwist=.5f,lowerArmTwist=.5f,
                upperLegTwist=.5f,lowerLegTwist=.5f,armStretch=0,legStretch=0,feetSpacing=0
            });
            if(rig && rig.isValid && rig.isHuman) return rig;
            Remove(rig);
            throw new InvalidOperationException("Cannot build Humanoid reference rig.");
        }

        Transform Bone(B id) => bones[(int)id];
        // 軸から向きを求める。前方が定まらない場合は指定された向きを保つ。
        // Builds an orientation from the axes, falling back when forward is ambiguous.
        static Quaternion Frame(Vector3 right,Vector3 up,Quaternion fallback)
        {
            Vector3 forward=Vector3.Cross(right.normalized,up.normalized);
            return forward.sqrMagnitude<.01f ? fallback : Quaternion.LookRotation(forward,up);
        }

        // Rotate each segment without changing its local position. Use the
        // bend plane for twist only while it is sufficiently well defined.
        // 骨長を保ったまま腕か脚を回転し、曲げ面が明確なときだけひねりを推定する。
        // Rotates an arm or leg at fixed lengths and estimates twist only from a well-defined bend plane.
        void Chain(B top,B middle,B end,Vector3 u,Vector3 v,bool leg,Quaternion basis)
        {
            var a=Bone(top);
            var b=Bone(middle);
            var c=Bone(end);
            if(u.sqrMagnitude<1e-8f || v.sqrMagnitude<1e-8f) return;
            u.Normalize();
            v.Normalize();
            var swing=Quaternion.FromToRotation(basis*b.localPosition,u)*basis;
            Vector3 bend=Vector3.ProjectOnPlane(v,u);
            Vector3 reference=Vector3.ProjectOnPlane(swing*(leg ? Vector3.back : Vector3.forward),u);
            float twist=Vector3.SignedAngle(reference,bend,u)*Mathf.InverseLerp(.07f,.36f,bend.magnitude);
            a.rotation=Quaternion.AngleAxis(twist,u)*swing;
            b.rotation=Quaternion.FromToRotation(c.position-b.position,v)*b.rotation;
            if(leg) c.rotation=basis;
        }

        // 33 MediaPipe-indexed points in a level Unity frame. The caller owns
        // the reusable HumanPose buffer. Absolute scale and position are ignored.
        /// <summary>
        /// 水平補正済みの33点から呼び出し元の HumanPose を更新する。点が無効な場合や体幹の軸が定まらない場合は false。
        /// <para>Writes a pose from 33 levelled Unity points into the caller's buffer. Returns false for invalid points or a degenerate torso.</para>
        /// </summary>
        public bool TryGetPose(Vector3[] p,ref HumanPose pose)
        {
            if(p==null || p.Length<33) return false;
            for(int i=0;i<33;i++)
                if(!(p[i].sqrMagnitude<float.PositiveInfinity)) return false;
            var up=(p[11]+p[12]-p[23]-p[24])*.5f;
            if(up.sqrMagnitude<1e-6f) return false;
            foreach(var t in bones) if(t) t.localRotation=Quaternion.identity;
            var hips=Bone(B.Hips);
            hips.localPosition=Vector3.up*.94f;
            var pelvis=Frame(p[24]-p[23],Vector3.up,Quaternion.identity);
            var chest=Frame(p[12]-p[11],up,pelvis);
            hips.rotation=pelvis;
            Bone(B.Spine).rotation=Quaternion.Slerp(pelvis,chest,.55f);
            Bone(B.Chest).rotation=chest;
            var head=Frame(p[8]-p[7],p[7]+p[8]-p[11]-p[12],chest);
            head=Quaternion.RotateTowards(chest,head,65);
            Bone(B.Neck).rotation=Quaternion.Slerp(chest,head,.45f);
            Bone(B.Head).rotation=head;
            Chain(B.LeftUpperArm,B.LeftLowerArm,B.LeftHand,p[13]-p[11],p[15]-p[13],false,chest);
            Chain(B.RightUpperArm,B.RightLowerArm,B.RightHand,p[14]-p[12],p[16]-p[14],false,chest);
            Chain(B.LeftUpperLeg,B.LeftLowerLeg,B.LeftFoot,p[25]-p[23],p[27]-p[25],true,pelvis);
            Chain(B.RightUpperLeg,B.RightLowerLeg,B.RightFoot,p[26]-p[24],p[28]-p[26],true,pelvis);
            handler.GetHumanPose(ref pose);
            return true;
        }

        static void Remove(UnityEngine.Object obj)
        {
            if(!obj) return;
            if(Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        /// <summary>
        /// 姿勢変換用のハンドラーと基準リグを解放する。
        /// <para>Releases the pose handler and reference rig.</para>
        /// </summary>
        public void Dispose()
        {
            handler?.Dispose();
            Remove(avatar);
            Remove(root);
        }
    }
}
