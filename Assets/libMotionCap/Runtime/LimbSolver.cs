using UnityEngine;

namespace LibMotionCap
{
    // Two-link IK, orthographic unless inverseFocal is set. Points are in image-height units, Y up, +Z away.
    // Only the two optional direction hints may come from a depth estimator.
    public sealed class LimbSolver
    {
        public struct Result
        {
            public Vector3 upper, lower;
            public float Angle => 180f - Vector3.Angle(upper, lower);
            public Vector3 Tip => upper + lower;
        }

        float a, b;
        readonly bool leg;
        Result last, velocity;
        float previousDt;
        long previous = -1;

        struct Path
        {
            public Result pose, speed;
            public float score;
        }
        Path[] history = new Path[4], next = new Path[4];
        bool hasPaths;

        /// <summary>
        /// 根元から中間関節、中間関節から末端までの長さを設定する。
        /// <para>Sets the root-to-joint and joint-to-tip lengths.</para>
        /// </summary>
        public void SetLengths(float upper, float lower)
        {
            if (!(upper > 0 && lower > 0)) throw new System.ArgumentOutOfRangeException();
            a = upper;
            b = lower;
        }

        /// <summary>
        /// 腕または脚に対応する二関節の推定器を初期化する。
        /// <para>Initializes a two-link solver for an arm or a leg.</para>
        /// </summary>
        public LimbSolver(float upperLength, float lowerLength, bool isLeg)
        {
            SetLengths(upperLength,lowerLength);
            leg = isLeg;
        }

        // 指定した奥行きの符号と骨長を使い、画像上の変位から3次元の骨ベクトルを求める。
        // Lifts a projected displacement to a 3D bone vector for a chosen depth sign and length.
        static Vector3 Lift(Vector2 xy, float length, float sign, Vector2 ray)
        {
            // Intersect the observation ray with the bone sphere.
            if(ray.sqrMagnitude>0)
            {
                float d=1+ray.sqrMagnitude, t=Vector2.Dot(xy,ray);
                float z=(-t+sign*Mathf.Sqrt(Mathf.Max(0,t*t+d*(length*length-xy.sqrMagnitude))))/d;
                Vector2 projected=xy+ray*z;
                return new Vector3(projected.x,projected.y,z);
            }
            // XY を縮めた後の丸め誤差から、存在しない奥行きを作らない。
            // Compute depth before clamping XY. A rounded, clamped vector can
            // be slightly shorter than the bone and create spurious depth.
            float depthSquared = length*length - xy.sqrMagnitude;
            var p = Vector2.ClampMagnitude(xy, length);
            return new Vector3(p.x, p.y, sign * Mathf.Sqrt(Mathf.Max(0, depthSquared)));
        }

        // Enforce length exactly and bound flexion. Axial twist is unobserved.
        // 骨長と曲げ角の制約を満たすように2本の骨を調整する。
        // Adjusts both segments to satisfy length and bend limits.
        Result Constrain(Vector3 u, Vector3 v)
        {
            u = u.normalized * a;
            v = Vector3.RotateTowards(u, v, (leg ? 150 : 155)*Mathf.Deg2Rad, 0).normalized * b;
            return new Result { upper = u, lower = v };
        }

        // center is the limb root relative to the principal point. Focal length
        // uses image heights. extension and lift are optional soft preferences.
        /// <summary>
        /// 各骨の奥行きの正負を組み合わせ、画像とのずれ、動きの連続性、任意の方向情報から姿勢を選ぶ。
        /// <para>Tests both depth signs per segment and chooses a pose using projection error, motion continuity and optional direction hints.</para>
        /// </summary>
        public Result Solve(Vector2 joint, Vector2 tip, float jointWeight, float tipWeight,
            long ms, Vector2? depthCosines = null, float depthTrust = 1,
            float? facing = null, bool multiple = false, Vector2 center=default,
            float inverseFocal=0, float extension=0, float lift=0, float elevation=0, Vector2 exitSide=default)
        {
            float dt = (ms - previous) * .001f;
            bool continuous = previous >= 0 && dt > 0 && dt < .25f;
            // 低 FPS と一時的な遅延の両方で外挿距離を抑える。
            // Limit extrapolation on slow streams and after a late frame.
            float horizon = Mathf.Min(dt, 1.5f*previousDt);
            horizon = Mathf.Min(horizon, .08f);
            var predicted = continuous ? Predict(last,velocity,horizon) : default;
            float temporal = continuous ? Mathf.Clamp(.0015f/dt, .01f, .10f) : 0;
            float depth = depthCosines.HasValue ? .075f*Mathf.Clamp01(depthTrust) : 0;
            // Signed view of torso: +1 front, -1 back, near zero in profile.
            float front = Mathf.Clamp(facing ?? 1f,-1,1);
            bool paths = multiple && hasPaths && continuous;
            float decay = Mathf.Exp(-dt/.16f);
            Vector2 hint = depthCosines.GetValueOrDefault();
            float best = float.PositiveInfinity;
            // 誤差は距離の二乗。骨長に合わせた許容幅内では先の候補を保持する。
            // Keep the earlier candidate on near ties. Scale the tolerance
            // like the squared residuals so it follows the apparent body size.
            float scoreTolerance = 1e-7f * (a*a + b*b);
            Result chosen = default;
            Result chosenParent = last, chosenPrior = velocity;
            Path extrapolated = new Path { score=float.PositiveInfinity };
            Vector2 ray1=(center+joint)*inverseFocal, ray2=(center+tip)*inverseFocal;
            Vector3 forward=Quaternion.AngleAxis(elevation,Vector3.right)*Vector3.forward;
            float stepSize=.32f/(1+Mathf.Max(ray1.sqrMagnitude,ray2.sqrMagnitude));
            // Try both depth signs for each segment. A small front-facing prior
            // breaks ties for a knee or forearm coming towards the camera.
            for (int k=0; k<(continuous && !multiple ? 5 : 4); k++)
            {
                var u=Lift(joint,a,(k&1)==0 ? -1 : 1,ray1).normalized*a;
                Result r = k == 4 ? predicted : Constrain(u,
                    Lift(tip-joint+(ray2-ray1)*u.z,b,(k&2)==0 ? -1 : 1,ray2));
                float pathCost = 0;
                Result parent = last;
                Result parentSpeed = velocity;
                if (paths)
                {
                    // Best predecessor for this sign pair. Decay old evidence by time,
                    // keeping a small switching cost relative to the displayed pose.
                    float min = float.PositiveInfinity;
                    foreach (var h in history)
                    {
                        var p = Predict(h.pose,h.speed,horizon);
                        float score = decay*h.score + temporal*DistanceSquared(p,r);
                        if (score >= min) continue;
                        min = score;
                        predicted = p;
                        parent = h.pose;
                        parentSpeed = h.speed;
                        pathCost = decay*h.score + .012f*DistanceSquared(last,r);
                    }
                }
                Path candidate = new Path { score=float.PositiveInfinity };
                for (int step=0; step<=6; step++)
                {
                    Vector3 e1 = (Vector2)r.upper - joint - ray1*r.upper.z;
                    Vector3 e2 = (Vector2)r.Tip - tip - ray2*r.Tip.z;
                    if(exitSide.x*e2.x>0) e2.x=0;
                    if(exitSide.y*e2.y>0) e2.y=0;
                    Vector3 du = r.upper - predicted.upper, dv = r.lower - predicted.lower;
                    float zu = r.upper.z-a*hint.x, zv = r.lower.z-b*hint.y;
                    float back = Mathf.Max(0,front*Vector3.Dot(forward,leg ? r.upper : r.lower));
                    float behind = facing.HasValue && !leg ? Mathf.Max(0,front*Vector3.Dot(forward,r.Tip)-.08f*(a+b)) : 0;
                    // Soft rest preference only for deep folds. A projected wrist
                    // near the shoulder can also be an arm pointing at the lens.
                    float fold = Mathf.Max(0, -Vector3.Dot(r.upper,r.lower)/(a*b) - .42f);
                    // At high hip flexion the ankle can end up close to the pelvis
                    // in the image. Penalise cancellation between the two links.
                    float legBack = Mathf.Max(0,Vector3.Dot(forward,r.Tip)+.25f*(a+b));
                    float cost = pathCost + lift*(.35f*legBack*legBack+.25f*back*back) + extension*(a*b-Vector3.Dot(r.upper,r.lower))
                        + .055f*behind*behind + jointWeight*e1.sqrMagnitude + tipWeight*e2.sqrMagnitude
                        + temporal*(du.sqrMagnitude + dv.sqrMagnitude)
                        + depth*(zu*zu+zv*zv) + .03f*back*back + .25f*a*b*fold*fold;
                    if (cost + scoreTolerance < best)
                    {
                        best = cost;
                        chosen = r;
                        chosenParent = parent;
                        chosenPrior = parentSpeed;
                    }
                    if (cost < candidate.score)
                        candidate = new Path { pose=r, score=cost };
                    if (step == 6) break;
                    // Project a gradient step back onto the two fixed-length bones.
                    e1.z = -Vector2.Dot(e1,ray1);
                    e2.z = -Vector2.Dot(e2,ray2);
                    Vector3 gu = jointWeight*e1 + tipWeight*e2 + temporal*du - .5f*extension*r.lower;
                    Vector3 gv = tipWeight*e2 + temporal*dv - .5f*extension*r.upper;
                    gu -= .25f*fold*r.lower;
                    gv -= .25f*fold*r.upper;
                    gu.z += depth*zu;
                    gv.z += depth*zv;
                    float shared=front*.055f*behind+lift*.35f*legBack;
                    gu += forward*(shared+(leg ? front*(.03f+.25f*lift)*back : 0));
                    gv += forward*(shared+(leg ? 0 : front*.03f*back));
                    r = Constrain(r.upper-stepSize*gu,r.lower-stepSize*gv);
                }
                if (multiple && continuous)
                    candidate.speed=Speed(candidate.pose,parent,parentSpeed,dt);
                if (k==4) extrapolated=candidate;
                else next[k]=candidate;
            }
            velocity = continuous ? Speed(chosen,chosenParent,chosenPrior,dt) : default;
            if (continuous) LimitDepth(ref velocity,chosen,best,extrapolated);
            if (multiple)
            {
                if (continuous)
                {
                    for(int i=0;i<4;i++)
                        LimitDepth(ref next[i].speed,next[i].pose,next[i].score,extrapolated);
                }
                // 同点処理で選んだ姿勢とは独立に、最小コストを基準にする。
                // Normalize paths by the true minimum even when a near tie won.
                float minimum = Mathf.Min(Mathf.Min(next[0].score, next[1].score),
                                          Mathf.Min(next[2].score, next[3].score));
                for(int i=0;i<4;i++) next[i].score -= minimum;
                (history,next) = (next,history);
            }
            hasPaths = multiple;
            previousDt = continuous ? dt : 0;
            last = chosen;
            previous = ms;
            return chosen;
        }

        /// <summary>
        /// 反転したコマの奥行き速度を次の予測に持ち越さない。
        /// <para>Discard Z velocity after a suspect observation, preserving XY motion.</para>
        /// </summary>
        public void DiscardDepthVelocity()
        {
            velocity.upper.z = velocity.lower.z = 0;
            if (!hasPaths) return;
            for (int i=0;i<history.Length;i++)
                history[i].speed.upper.z = history[i].speed.lower.z = 0;
        }

        static float DistanceSquared(Result x, Result y) =>
            (x.upper-y.upper).sqrMagnitude + (x.lower-y.lower).sqrMagnitude;

        // 骨長に対する微小変位を除き、同方向の速度だけを時間に応じて平滑化する。
        // Ignore sub-threshold motion and carry past velocity only through consistent motion.
        static Vector3 SegmentSpeed(Vector3 delta, Vector3 prior, float length, float dt)
        {
            float gain = Mathf.InverseLerp(.005f*length,.02f*length,delta.magnitude);
            if (gain==0) return Vector3.zero;
            Vector3 current = (.5f/dt)*delta;
            float memory = Vector3.Dot(current,prior)>0 ? .045f/(.045f+dt) : 0;
            return gain*Vector3.Lerp(current,prior,memory);
        }

        static Result Speed(Result x, Result y, Result prior, float dt) => new Result {
            upper = SegmentSpeed(x.upper-y.upper,prior.upper,x.upper.magnitude,dt),
            lower = SegmentSpeed(x.lower-y.lower,prior.lower,x.lower.magnitude,dt)
        };

        // 同程度の評価で奥行きが異なる候補があれば、その骨の Z 速度だけを弱める。
        // Competing depth solutions reduce Z extrapolation per segment, not XY tracking.
        void LimitDepth(ref Result speed, Result pose, float score, Path extrapolated)
        {
            float margin=.001f*(a*a+b*b);
            float upper=1, lower=1;
            for(int i=0;i<=4;i++)
            {
                Path alt=i==4 ? extrapolated : next[i];
                if (alt.score>=score+margin) continue;
                float ambiguity=1-Mathf.Clamp01((alt.score-score)/margin);
                upper=Mathf.Min(upper,1-ambiguity*Mathf.InverseLerp(.05f*a,.2f*a,Mathf.Abs(alt.pose.upper.z-pose.upper.z)));
                lower=Mathf.Min(lower,1-ambiguity*Mathf.InverseLerp(.05f*b,.2f*b,Mathf.Abs(alt.pose.lower.z-pose.lower.z)));
            }
            speed.upper.z*=upper;
            speed.lower.z*=lower;
        }

        // 前の姿勢を速度で外挿し、骨長と曲げ角を再度制約する。
        // Extrapolates the pose using velocity and reapplies length and bend constraints.
        Result Predict(Result pose, Result speed, float dt) => Constrain(
            pose.upper + Vector3.ClampMagnitude(speed.upper*dt,.25f*a),
            pose.lower + Vector3.ClampMagnitude(speed.lower*dt,.25f*b));
    }
}
