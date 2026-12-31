using UnityEngine;

namespace LibMotionCap
{
    // A sustained folded limb facing away can be a stale depth branch.
    public sealed class LimbRecovery
    {
        float backwards, angle;
        long since=-1, previous=-1;
        /// <summary>
        /// 解いた腕や脚の折れ方を調べ、奥行きの選択を見直す候補を記録する。
        /// <para>Examines the solved bend for signs of a stale depth choice.</para>
        /// </summary>
        public void Observe(LimbSolver.Result r,bool leg)
        {
            backwards=leg ? r.upper.normalized.z : r.lower.normalized.z;
            angle=r.Angle;
        }
        /// <summary>
        /// 不自然な折れが続き、再推定すべきときに true を返す。
        /// <para>Requests another solve when a suspicious fold persists.</para>
        /// </summary>
        public bool Retry(float facing,long ms)
        {
            if(ms-previous>240 || facing<.55f || backwards<.35f || angle>115)
                since=-1;
            else if (since<0) since=ms;
            previous=ms;
            if(since<0 || ms-since<95) return false;
            since=-1;
            return true;
        }
    }
    // Compare the anatomical L-R separation, not which side of the screen
    // a wrist happens to be on. A real turn normally passes through profile.
    public sealed class LimbIdentity
    {
        Vector2 shoulders, hips;
        long last = -1, stable = -1;
        int consistent;
        long narrowSince=-1;
        bool narrowBody;

        /// <summary>
        /// 左右判定に使う体の向きの履歴を消す。
        /// <para>Clears the orientation history used for left/right checks.</para>
        /// </summary>
        public void Reset()
        {
            last = stable = narrowSince = -1;
            consistent = 0;
            narrowBody=false;
            shoulders = hips = default;
        }

        // Return mask: 1 shoulders/arms, 2 hips/legs, 3 both. Inputs are left minus right.
        /// <summary>
        /// 肩・腰・膝・足首の左右差からラベルの反転を判定する。戻り値のビット値は上半身が1、下半身が2。
        /// <para>Checks left-minus-right vectors for swapped labels. The returned mask uses 1 for upper body and 2 for lower body.</para>
        /// </summary>
        public int Update(Vector2 s,Vector2 h,Vector2 k,Vector2 f,long ms)
        {
            bool fresh = last>=0 && ms>last && ms-last<=230;
            // Sparse input can skip the few correct samples in a burst.
            float holdMs = Mathf.Clamp(10f * (ms-last), 450f, 1200f);
            last=ms;
            float upper=Match(shoulders,s), lower=Match(hips,h);
            float leg=Match(hips,k)+Match(hips,f);
            // Do not follow a single suspect frame. Let the reference expire
            // during a turn, sustained reversal, occlusion or camera cut.
            if(!fresh || ms-stable>holdMs)
            {
                consistent=0;
                narrowSince=-1;
            }
            if(consistent>=2)
            {
                if (s.magnitude < .35f*shoulders.magnitude)
                {
                    if (narrowSince<0) narrowSince=ms;
                    // A single narrow shoulder line also occurs when only the
                    // lower labels flip. Look for a profile across the torso.
                    narrowBody=h.magnitude<.35f*hips.magnitude && k.magnitude<.65f*hips.magnitude;
                    if (ms-narrowSince>60) consistent=0;
                }
                else
                {
                    // At low rates a profile may last only one observation.
                    // Check elapsed time before discarding the narrow interval.
                    if(narrowSince>=0 && narrowBody && ms-narrowSince>60 && upper<0 && lower<0)
                        consistent=0;
                    narrowSince=-1;
                }
                // Shortening makes the usual torso match inconclusive. Require
                // both knees and both ankles to corroborate an abrupt reversal.
                if(consistent>=2 && lower<-.15f && Match(hips,k)<-.5f && Match(hips,f)<-.5f)
                {
                    if(upper>.45f) return 2;
                    if(upper<-.25f) return 3;
                }
                if(consistent>=2 && upper<-.4f && (lower<-.08f || leg<-.75f))
                    return leg>.8f ? 1 : 3;
                if(consistent>=2 && lower<-.45f && leg<-.8f && upper>.35f)
                    return 2;
            }
            if(Vector2.Dot(s,h)<=0 || h.magnitude<.022f || s.magnitude<.05f) return 0;
            if(consistent>0 && upper>.45f && lower>.25f)consistent++;
            else consistent=1;
            shoulders=s;
            hips=h;
            stable=ms;
            return 0;
        }

        static float Match(Vector2 a,Vector2 b) =>
            2*Vector2.Dot(a,b)/(a.sqrMagnitude+b.sqrMagnitude+.0016f);
    }

    public sealed class LimbMotion
    {
        long time=-1;
        LimbSolver.Result last;

        /// <summary>
        /// 経過時間に応じて各骨の向きの急変を抑える。
        /// <para>Limits abrupt changes in segment directions according to elapsed time.</para>
        /// </summary>
        public LimbSolver.Result Update(LimbSolver.Result r,long ms)
        {
            float dt=(ms-time)*.001f;
            if(time>=0 && dt>0 && dt<.25f)
            {
                r.upper=Limit(last.upper,r.upper,dt);
                r.lower=Limit(last.lower,r.lower,dt);
            }
            last=r;
            time=ms;
            return r;
        }

        static Vector3 Limit(Vector3 a,Vector3 b,float dt)
        {
            float angle=Vector3.Angle(a,b);
            float blend=1-Mathf.Exp(-dt*(20+Mathf.Min(100,angle*3.7f)));
            return Vector3.RotateTowards(a.normalized,b.normalized,
                Mathf.Min(24*dt,angle*Mathf.Deg2Rad*blend),0)*b.magnitude;
        }
    }
}
