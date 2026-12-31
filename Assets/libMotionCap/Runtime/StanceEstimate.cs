using UnityEngine;

namespace LibMotionCap
{
    // Optional prior for a two-foot stance. All points share one isotropic
    // image plane. No world depth, camera pitch or personal measurements.
    public sealed class StanceEstimate
    {
        long last = -1;
        float weight, span, stableTime;
        Vector2 left, right;

        /// <summary>
        /// 画像上で両脚が安定して伸びている度合いから立位補正の強さを求める。
        /// <para>Estimates the standing correction weight from stable, extended legs in the image.</para>
        /// </summary>
        public float Update(Vector2 shoulders, Vector2 hipL, Vector2 hipR,
            Vector2 kneeL, Vector2 kneeR, Vector2 ankleL, Vector2 ankleR,
            float confidence, long ms)
        {
            Vector2 axis = (hipL+hipR)*.5f - shoulders;
            Vector2 a = ankleL-hipL, b = ankleR-hipR;
            float length = (a.magnitude+b.magnitude)*.5f;
            float dt = (ms-last)*.001f;
            bool fresh = last>=0 && dt>0 && dt<=.23f;
            last = ms;
            if (!fresh) weight = span = stableTime = 0;
            float move = Mathf.Max((left-ankleL).magnitude,(right-ankleR).magnitude);
            left=ankleL;
            right=ankleR;
            if (!fresh || length<.05f || axis.magnitude<.04f)
            {
                stableTime=0;
                return weight=0;
            }

            float bend = Mathf.Max(Vector2.Angle(kneeL-hipL,ankleL-kneeL),
                                   Vector2.Angle(kneeR-hipR,ankleR-kneeR));
            float tilt = Mathf.Max(Vector2.Angle(axis,a),Vector2.Angle(axis,b));
            float quality = Mathf.InverseLerp(.25f,.65f,confidence)
                * Mathf.InverseLerp(18,11,bend)
                * Mathf.InverseLerp(32,17,tilt)
                * Mathf.InverseLerp(1.12f,1.37f,length/axis.magnitude)
                * Mathf.InverseLerp(.22f,.08f,Mathf.Abs(a.magnitude-b.magnitude)/length)
                * Mathf.InverseLerp(.12f+dt,.04f+.25f*dt,move/length);
            // A simultaneous loss of projected reach can be a frontal squat,
            // even if knee and ankle are still collinear in the image.
            if (move>.18f*length) span=0;
            if (quality>.7f && span==0) span=length;
            if (span>0)
            {
                quality *= Mathf.InverseLerp(.86f,.94f,length/span);
                if (quality>.7f) span=Mathf.Lerp(span,length,1-Mathf.Exp(-dt*2));
            }
            stableTime = quality>.55f ? stableTime+Mathf.Min(dt,.07f) : 0;
            if (weight<.01f && stableTime<.14f) return weight=0;
            weight=Mathf.Lerp(weight,quality,1-Mathf.Exp(-dt/(quality>weight ? .12f : .035f)));
            weight=Mathf.Min(weight,Mathf.InverseLerp(22,12,bend));
            return weight<.01f ? 0 : weight;
        }

        // Keep the two lengths fixed. The display converts the resulting leg
        // back to the locally observed image scale, leaving solver state intact.
        /// <summary>
        /// 骨長を保ち、画像で観測した膝の曲がりを残しながら立位に近づける。
        /// <para>Blends toward standing while preserving segment lengths and the observed in-plane knee bend.</para>
        /// </summary>
        public static LimbSolver.Result Apply(LimbSolver.Result pose,Vector2 mid,Vector2 end,float amount,float elevation=0)
        {
            if (amount<=0 || mid.sqrMagnitude<.0001f || (end-mid).sqrMagnitude<.0001f) return pose;
            // Retain the observed in-plane knee angle instead of locking it.
            var rotation=Quaternion.AngleAxis(elevation,Vector3.right);
            pose.upper=Vector3.Slerp(pose.upper.normalized,rotation*(Vector3)mid.normalized,amount)*pose.upper.magnitude;
            pose.lower=Vector3.Slerp(pose.lower.normalized,rotation*(Vector3)(end-mid).normalized,amount)*pose.lower.magnitude;
            return pose;
        }
    }
}
