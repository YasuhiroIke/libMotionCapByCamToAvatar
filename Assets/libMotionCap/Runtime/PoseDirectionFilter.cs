using UnityEngine;

namespace LibMotionCap
{
    // One stream, before retargeting. Filter directions in a common frame so
    // shoulder jitter does not rotate the entire arm. No future samples.
    public sealed class PoseDirectionFilter
    {
        readonly Vector3[] directions=new Vector3[13];
        readonly float[] motion=new float[13];
        long previous=-1;
        /// <summary>
        /// 次の入力から平滑化をやり直す。
        /// <para>Restarts smoothing at the next sample.</para>
        /// </summary>
        public void Reset() => previous=-1;

        // 小さな方向の揺れを抑え、大きな動きには素早く追従する。
        // Damps small angular changes while responding quickly to large movements.
        Vector3 Filter(int index,Vector3 v,float dt,float chainAngle=0)
        {
            Vector3 old=directions[index];
            Vector3 current=v.normalized;
            if(dt>0 && old.sqrMagnitude>.5f && current.sqrMagnitude>.5f)
            {
                // A large departure from the filtered direction opens the filter
                // immediately. Small changes still converge, even in slow poses.
                float move=Mathf.InverseLerp(2,13,Mathf.Max(chainAngle,Vector3.Angle(old,current)));
                // Keep the end of a fast reach from being treated as jitter.
                move=motion[index]=Mathf.Max(move,motion[index]*Mathf.Exp(-dt/.09f));
                // At 5-10 Hz retain some previous direction for small errors.
                float alpha=Mathf.Lerp(1-Mathf.Exp(-Mathf.Min(dt,.08f)/.105f),1,move*move*(3-2*move));
                current=Vector3.Slerp(old,current,alpha).normalized;
            }
            else motion[index]=0;
            directions[index]=current;
            return current*v.magnitude;
        }

        // Mutates a private copy of the 33 points used by HumanoidPoseSource.
        // Never pass the recorded or shared landmark buffer.
        /// <summary>
        /// 先読みせずに骨の方向を平滑化し、33点の配列を直接更新する。元の座標を残す場合はコピーを渡す。
        /// <para>Smooths bone directions in place without lookahead. Pass a copy of the 33 points to preserve the original.</para>
        /// </summary>
        public void Apply(Vector3[] p,long ms)
        {
            float dt=previous>=0 && ms>previous && ms-previous<=230 ? (ms-previous)*.001f : 0;
            previous=ms;
            var pelvis=(p[23]+p[24])*.5f;
            var chest=(p[11]+p[12])*.5f;
            var ears=(p[7]+p[8])*.5f;
            var hipAxis=Filter(0,p[24]-p[23],dt)*.5f;
            var shoulderAxis=Filter(1,p[12]-p[11],dt)*.5f;
            var earAxis=Filter(2,p[8]-p[7],dt)*.5f;
            var trunk=Filter(3,chest-pelvis,dt);
            var neck=Filter(4,ears-chest,dt);
            for(int k=0;k<4;k++)
            {
                int root=k<2 ? 11+k : 21+k;
                int j=5+2*k;
                Vector3 u=p[root+2]-p[root],v=p[root+4]-p[root+2];
                // Keep both links in phase when they move in opposite directions.
                float angle=Mathf.Max(Vector3.Angle(directions[j],u),Vector3.Angle(directions[j+1],v));
                var upper=Filter(j,u,dt,angle);
                var lower=Filter(j+1,v,dt,angle);
                float sign=(k&1)==0 ? -1 : 1;
                p[root]=pelvis+(k<2 ? trunk+sign*shoulderAxis : sign*hipAxis);
                p[root+2]=p[root]+upper;
                p[root+4]=p[root+2]+lower;
            }
            p[7]=pelvis+trunk+neck-earAxis;
            p[8]=pelvis+trunk+neck+earAxis;
        }
    }
}
