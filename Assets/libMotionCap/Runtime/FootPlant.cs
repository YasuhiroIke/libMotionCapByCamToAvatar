using UnityEngine;

namespace LibMotionCap
{
    // One state per foot. All image measurements use image heights, Y up.
    // Anchors are horizontal positions in the receiving avatar's reference frame.
    public sealed class FootPlant
    {
        public struct Target
        {
            public Vector2 point;
            public float weight;

            /// <summary>
            /// 再生時に接地位置と拘束の強さを一緒に補間する。
            /// <para>Interpolates the anchor and its influence together during playback.</para>
            /// </summary>
            public static Target Blend(Target a,Target b,float t)
            {
                if(a.weight<=0) a.point=b.point;
                if(b.weight<=0) b.point=a.point;
                return new Target { point=Vector2.Lerp(a.point,b.point,t),
                    weight=Mathf.Lerp(a.weight,b.weight,t) };
            }
        }

        Vector2 start;
        long since=-1,last=-1;
        Target target;

        /// <summary>
        /// この足の接地履歴を破棄する。
        /// <para>Discards contact history for this foot.</para>
        /// </summary>
        public void Reset()
        {
            last=since=-1;
            target=default;
        }

        /// <summary>
        /// 足首の動きと足の浮きから接地を判定し、アバターの水平面上の固定位置と重みを返す。
        /// <para>Uses ankle motion and lift to estimate contact and return a weighted anchor in the avatar's horizontal plane.</para>
        /// </summary>
        public Target Observe(long ms,Vector2 ankle,float scale,float lift,Vector2 foot,
            float legLength,bool observed)
        {
            if(last<0 || ms<=last || ms-last>230) Reset();
            float dt=(ms-last)*.001f;
            last=ms;
            if(!observed || scale<.06f || lift>.32f*scale)
            {
                since=-1;
                return target=default;
            }
            float travel=(ankle-start).magnitude/scale;
            if(since<0 || travel>.18f)
            {
                start=ankle;
                since=ms;
                target=new Target { point=foot };
                return target;
            }
            // Moving the ankle or lifting it releases the constraint. The rig's
            // estimated Z alone is too noisy to determine ground contact.
            if(ms-since<=230 && target.weight<.8f)
                target.point=Vector2.Lerp(target.point,foot,1-Mathf.Exp(-dt/.09f));
            float stable=Mathf.InverseLerp(65,200,ms-since);
            float still=Mathf.InverseLerp(.18f,.11f,travel);
            float low=Mathf.InverseLerp(.32f,.14f,lift/scale);
            float reach=Mathf.InverseLerp(.60f,.32f,(foot-target.point).magnitude/legLength);
            target.weight=Mathf.Min(low,Mathf.MoveTowards(target.weight,stable*still*reach,dt*6));
            return target;
        }
    }
}
