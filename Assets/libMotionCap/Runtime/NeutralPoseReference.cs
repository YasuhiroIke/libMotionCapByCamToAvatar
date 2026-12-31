using UnityEngine;

namespace LibMotionCap
{
    // Optional reference from a quiet, front-facing, arms-down interval.
    // Projection and arm ratios use only XY. World Z is used only for pitch.
    public sealed class NeutralPoseReference
    {
        public float Pitch { get; private set; }
        public float Upper { get; private set; } = StandardBodyProfile.UpperArm;
        public float Lower { get; private set; } = StandardBodyProfile.Forearm;
        public float Relaxed { get; private set; }
        public bool Ready { get; private set; }
        long last=-1, start=-1, acquired;
        int count;
        float meanPitch, meanUpper, meanLower;
        Vector2 left, right, pelvis;

        /// <summary>
        /// 静止姿勢の計測を破棄し、基準を取り直せる状態に戻す。
        /// <para>Discards the resting pose so a new reference can be acquired.</para>
        /// </summary>
        public void Reset()
        {
            last=start=-1;
            Ready=false;
            Pitch=Relaxed=0;
            Upper=StandardBodyProfile.UpperArm;
            Lower=StandardBodyProfile.Forearm;
        }

        /// <summary>
        /// 正面で腕を下ろした安定区間から、画像上の腕の比率と3次元の体幹の傾きを求める。
        /// <para>Uses a steady, front-facing rest pose to estimate arm proportions in XY and torso pitch in 3D.</para>
        /// </summary>
        public void Update(Vector3[] image,Vector3[] world,float[] reliability,float aspect,
            float stance,float height,long ms)
        {
            if (last>=0 && (ms<=last || ms-last>500)) Reset();
            float dt=last<0 ? 0 : (ms-last)*.001f;
            last=ms;
            Vector2 P(int i) => new Vector2(image[i].x*aspect,-image[i].y);
            Vector2 hips=.5f*(P(23)+P(24)), shoulders=.5f*(P(11)+P(12));
            Vector2 down=hips-shoulders;
            float trunk=down.magnitude;
            float motion=Mathf.Max((left-P(15)).magnitude,(right-P(16)).magnitude);
            motion=Mathf.Max(motion,(pelvis-hips).magnitude);
            left=P(15);
            right=P(16);
            pelvis=hips;
            bool hanging=dt>0 && dt<=.23f && stance>.8f && trunk>.06f &&
                -down.y>.95f*trunk && Mathf.Abs(P(11).x-P(12).x)>.48f*trunk &&
                motion<trunk*(.055f+.55f*dt);
            float upper=0,lower=0;
            for(int i=11;i<=12;i++)
            {
                Vector2 u=P(i+2)-P(i), v=P(i+4)-P(i+2);
                hanging &= reliability[i]>.65f && reliability[i+2]>.65f && reliability[i+4]>.65f &&
                    Vector2.Angle(u,v)<18 && Vector2.Dot(u+v,down.normalized)>.76f*trunk &&
                    Vector2.Angle(u+v,down)<24;
                upper+=.5f*u.magnitude;
                lower+=.5f*v.magnitude;
            }
            if (!hanging || !StandingPitch.TryMeasure(world,reliability,out float pitch) ||
                Mathf.Abs(pitch)>14 || (Ready && Mathf.Abs(pitch-meanPitch)>9))
            {
                start=-1;
                Relaxed=0;
                return;
            }
            // Allow the tracker to settle immediately after acquisition.
            // Freeze the reference before subsequent actions can alter it.
            if (!Ready)
            {
                if (start<0 || Mathf.Abs(pitch-meanPitch)>6)
                {
                    start=ms;
                    count=0;
                }
                float t=1f/++count;
                meanPitch=Mathf.Lerp(meanPitch,pitch,t);
                if (height>0)
                {
                    meanUpper=Mathf.Lerp(meanUpper,upper/height,t);
                    meanLower=Mathf.Lerp(meanLower,lower/height,t);
                }
                if (count<5 || ms-start<450) return;
                Ready=true;
                acquired=ms;
            }
            else if (ms-acquired<1600)
            {
                float t=1-Mathf.Exp(-dt/.25f);
                meanPitch=Mathf.Lerp(meanPitch,pitch,t);
                if (height>0)
                {
                    meanUpper=Mathf.Lerp(meanUpper,upper/height,t);
                    meanLower=Mathf.Lerp(meanLower,lower/height,t);
                }
            }
            float blend=1-Mathf.Exp(-dt/.18f);
            Pitch=Mathf.Lerp(Pitch,meanPitch,blend);
            if (height>0)
            {
                Upper=Mathf.Lerp(Upper,Mathf.Clamp(meanUpper,.12f,.18f),blend);
                Lower=Mathf.Lerp(Lower,Mathf.Clamp(meanLower,.11f,.16f),blend);
            }
            Relaxed=Mathf.Lerp(Relaxed,stance,blend);
        }
    }
}
