using System.Collections.Generic;
using UnityEngine;

namespace LibMotionCap
{
    // Use one consistent unit per instance (image heights or body heights). Feed both sides into one instance.
    public sealed class OnlineBoneLength
    {
        readonly List<float> sorted = new List<float>();
        readonly Queue<(long time,float value)> window = new Queue<(long,float)>();
        long previous = -1;
        public float Value { get; private set; }

        /// <summary>
        /// 左右共通の骨長推定に使える観測を、直近12秒の窓に追加する。
        /// <para>Adds an accepted length to the 12-second window shared by both sides.</para>
        /// </summary>
        public void Observe(float length, float confidence, long ms)
        {
            if (confidence < .7f || length < .01f || length > 1) return;
            while (window.Count>0 && ms-window.Peek().time > 12000)
                sorted.Remove(window.Dequeue().value);
            window.Enqueue((ms,length));
            int at = sorted.BinarySearch(length);
            sorted.Insert(at < 0 ? ~at : at,length);
        }

        /// <summary>
        /// 短く投影された骨の影響を抑えるため、95パーセンタイルを追跡し、短くなる方向にはゆっくり追従する。
        /// <para>Tracks the 95th percentile to reduce foreshortening bias, adapting more slowly to decreases.</para>
        /// </summary>
        public float Update(long ms)
        {
            if (sorted.Count < 6 || ms==previous) return Value;
            float target = sorted[Mathf.FloorToInt(.95f*(sorted.Count-1))];
            float elapsed = Mathf.Clamp((ms-previous)*.001f,0,.25f);
            Value = previous<0 ? target : Mathf.Lerp(Value,target,1-Mathf.Exp(-elapsed/(target>Value ? .65f : 4)));
            previous = ms;
            return Value;
        }
    }

    public sealed class FacingEstimate
    {
        long last = -1;
        float front;

        // Width along the image X axis relative to torso height is a rough
        // facing cue. Suppress it if hips and shoulders disagree.
        /// <summary>
        /// 肩と腰の見かけの横幅から正面・側面・背面の向きを推定する。
        /// <para>Estimates facing from the signed widths of the shoulders and hips.</para>
        /// </summary>
        public float Update(Vector2 ls,Vector2 rs,Vector2 lh,Vector2 rh,float confidence,long ms)
        {
            float torso = .5f*(ls+rs-lh-rh).magnitude;
            float shoulders = ls.x-rs.x, hips = lh.x-rh.x;
            float view = shoulders*hips<=0 || torso<.05f ? 0 :
                confidence*Mathf.Clamp((shoulders+hips)/torso,-1,1);
            front = last<0 ? view : Mathf.Lerp(front,view,1-Mathf.Exp(-(ms-last)/145f));
            last = ms;
            return front;
        }
    }

    public sealed class DepthReliability
    {
        Vector2 lengths, cosines;
        long last = -1;
        /// <summary>
        /// 骨長と奥行き方向の変動から、Z の補助情報に与える重みを求める。
        /// <para>Weights depth hints by the stability of segment lengths and depth directions.</para>
        /// </summary>
        public float Update(Vector3 upper,Vector3 lower, float confidence,long ms)
        {
            Vector2 size = new Vector2(upper.magnitude,lower.magnitude);
            if (size.x<.001f || size.y<.001f) return 0;
            Vector2 z = new Vector2(upper.normalized.z,lower.normalized.z);
            if (last<0 || ms-last>500) { lengths=size; cosines=z; }
            float dt=Mathf.Clamp((ms-last)*.001f,.01f,.5f);
            float change=Mathf.Max(Mathf.Abs(size.x/lengths.x-1),Mathf.Abs(size.y/lengths.y-1));
            float jump=(z-cosines).magnitude;
            float trust=confidence*Mathf.InverseLerp(.5f,.1f,change)
                *Mathf.InverseLerp(1.25f+dt,.25f+dt,jump);
            lengths=Vector2.Lerp(lengths,size,confidence*(1-Mathf.Exp(-dt/2f)));
            cosines=z;
            last=ms;
            return trust;
        }
    }
}
