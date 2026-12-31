using UnityEngine;

namespace LibMotionCap
{
    // MakeHuman hm08 / default rig measurements, CC0 1.0.
    // See ThirdParty/MakeHuman/NOTICE.md for attribution and derivation.
    public static class StandardBodyProfile
    {
        public const float UpperArm = .136632441f;
        public const float Forearm = .135852476f;
        public const float Thigh = .252884432f;
        public const float Shin = .229146160f;
        public const float ShoulderWidth = .201348829f;
        public const float HipWidth = .132499745f;
        public const float Torso = .285715507f;
    }

    // One instance per stream. Input and output use isotropic image units.
    // Height here is an apparent scale, not the person's physical height.
    public sealed class BodyProjectionScale
    {
        float height;
        long last = -1;

        /// <summary>
        /// 画像上の身長の推定履歴を破棄する。
        /// <para>Clears the apparent-height estimate.</para>
        /// </summary>
        public void Reset()
        {
            height = 0;
            last = -1;
        }

        // Pass zero for unavailable measurements. Sum the projected thigh and
        // shin on each side to avoid treating lateral knee flexion as a zoom.
        /// <summary>
        /// 体幹と左右の脚の投影長から、画像上の身長を推定する。取得できない長さにはゼロを渡す。
        /// <para>Estimates apparent height from projected torso and leg lengths. Pass zero for missing measurements.</para>
        /// </summary>
        public float Update(float torso, float leftLeg, float rightLeg, long ms)
        {
            long dt = ms-last;
            if (dt<=0 || dt>300) Reset();
            if (!(torso>0)) return height;
            float target = torso/StandardBodyProfile.Torso;
            float longest = Mathf.Max(leftLeg,rightLeg)/(StandardBodyProfile.Thigh+StandardBodyProfile.Shin);
            if (longest>0)
            {
                // Prefer leg reach near upright. If both legs point toward the
                // lens or the torso folds, avoid trusting the shortened cue.
                float ratio = longest/target;
                float weight = Mathf.InverseLerp(.75f,.94f,ratio);
                target = Mathf.Lerp(target,longest,weight);
            }
            height = last<0 ? target : Mathf.Lerp(height,target,1-Mathf.Exp(-dt/140f));
            last = ms;
            return height;
        }
    }
}
