using System;
using UnityEngine;

namespace LibMotionCap
{
    public struct PoseQuality
    {
        public int Swaps; // 1 upper body, 2 lower body
        public int AbruptSwaps; // Same mask, first sample only, away from a profile.
        public uint Jumps, Corrected; // bit per landmark, only indices 13-16 and 25-28
        public uint Edge, Overlap; // edge observations and suspected duplicate joints
        public bool SmallTorso, TrackBreak, PoseHeld;
        public float TorsoHeightRatio;
    }

    // One instance per stream. Normalized image coordinates, 33-point pose order.
    // Results are borrowed until the next Process call. Input buffers stay raw.
    public sealed class PosePreprocessor
    {
        public bool CorrectSides = true;
        public bool CorrectJumps = true;
        public bool HoldCollapsedPose = true;
        public bool DetectHandOverlap;
        [Obsolete("Use DetectHandOverlap. Visibility is now preserved. Read Reliability for IK weights.")]
        public bool AdjustVisibility { get => DetectHandOverlap; set => DetectHandOverlap=value; }
        public float MinTorsoRatio; // Zero disables the optional size warning.
        public Vector3[] Image { get; } = new Vector3[33];
        public Vector3[] World { get; } = new Vector3[33];
        public float[] Visibility { get; } = new float[33];
        public float[] Presence { get; } = new float[33];
        readonly LandmarkReliability reliability = new LandmarkReliability();
        public float[] Reliability => reliability.Values;

        readonly LimbIdentity identity = new LimbIdentity();
        long profileSince = -1;
        static readonly int[] Roots = {11,12,23,24};
        readonly Vector3[] previous = new Vector3[33], previousWorld = new Vector3[33];
        readonly Vector2[] velocity = new Vector2[33];
        readonly float[] speed = new float[33];
        readonly long[] exitTime = { -1,-1 };
        long last;
        float aspect, scale;
        int history, previousSwaps;
        bool sides;

        /// <summary>
        /// 追跡履歴を破棄し、新しい映像や人物の入力に備える。
        /// <para>Clears tracking history for a new stream or subject.</para>
        /// </summary>
        public void Reset()
        {
            identity.Reset();
            profileSince = -1;
            reliability.Reset();
            history = 0;
            previousSwaps = 0;
            exitTime[0]=exitTime[1]=-1;
            Array.Clear(speed, 0, speed.Length);
        }

        Vector2 XY(Vector3 p) => new Vector2(p.x * aspect, p.y);
        Vector2 Pair(int i) => XY(Image[i] - Image[i+1]);
        static Vector3 Center(Vector3[] p) => (p[11]+p[12]+p[23]+p[24])*.25f;
        static float TorsoLength(Vector3[] p) => .5f*(p[11]+p[12]-p[23]-p[24]).magnitude;

        // 直前まで肩幅が保たれていた人だけを対象に、左右が重なる異常を検出する。
        // Require a usable previous shoulder span before rejecting collapsed landmarks.
        bool Collapsed(Vector3[] image, Vector3[] world, float torso)
        {
            float length = TorsoLength(world);
            if (length <= .1f || (previousWorld[11]-previousWorld[12]).magnitude <= .45f*TorsoLength(previousWorld))
                return false;
            Vector2 shoulders = XY(image[11]-image[12]);
            float width = (world[11]-world[12]).magnitude;
            if (shoulders.magnitude < .30f*torso && width < .30f*length) return true;

            // 全身の左右交換直後に、肩と腰の並びが食い違ったまま両方が縮む場合。
            // After a full swap, both spans can shrink with conflicting image directions.
            return previousSwaps == 3 && width < .45f*length &&
                (world[23]-world[24]).magnitude < .25f*length &&
                Vector2.Dot(shoulders,XY(image[23]-image[24])) < 0;
        }

        // 横向きや低頻度入力では実際の回転を飛び越すため、奥行きを保持しない。
        // A profile or long interval can hide a real turn. Only flag abrupt
        // changes in raw order relative to the previously corrected frame.
        int AbruptSwaps(int swaps, Vector2 shoulders, Vector2 hips, float torso, long dt)
        {
            int onset = swaps & ~previousSwaps;
            if (onset == 0 || history == 0 || dt <= 0 || dt > 150 || torso <= .01f) return 0;
            float oldShoulders = XY(previous[11]-previous[12]).x / scale;
            float newShoulders = shoulders.x / torso;
            if (Mathf.Abs(oldShoulders) <= .30f || Mathf.Abs(newShoulders) <= .30f) return 0;
            float oldHips = XY(previous[23]-previous[24]).x / scale;
            float newHips = hips.x / torso;
            int reversed = oldShoulders*newShoulders < 0 ? 1 : 0;
            if (oldHips*newHips < 0 && Mathf.Abs(oldHips) > .12f && Mathf.Abs(newHips) > .12f)
                reversed |= 2;
            return onset & reversed;
        }

        /// <summary>
        /// 肩と腰が画像上で狭まり、耳と肩の奥行き差も同じ向きなら横向きの候補とする。
        /// <para>Checks for a narrow torso in the image with matching ear and shoulder depth order.</para>
        /// </summary>
        bool IsProfile(Vector2 shoulders, Vector2 hips, float torso)
        {
            if (Mathf.Abs(shoulders.x) >= .30f * torso || Mathf.Abs(hips.x) >= .20f * torso)
                return false;

            float worldTorso = TorsoLength(World);
            float earDepth = World[7].z - World[8].z;
            float shoulderDepth = World[11].z - World[12].z;
            return worldTorso > .1f && Mathf.Abs(earDepth) > .16f * worldTorso &&
                Mathf.Abs(shoulderDepth) > .33f * worldTorso && earDepth * shoulderDepth > 0;
        }

        // Optional lookahead confirms an isolated excursion. Without it we
        // report jumps but never replace a sample on prediction alone.
        /// <summary>
        /// 元の33点を保持したまま補正結果と診断情報を更新する。先読みがない場合、座標の急変は検出だけ行う。
        /// <para>Updates corrected buffers and diagnostics while preserving the raw input. Without lookahead, jumps are flagged only.</para>
        /// </summary>
        public PoseQuality Process(Vector3[] image, Vector3[] world, float[] visibility,
            int width, int height, long ms, Vector3[] nextImage=null, Vector3[] nextWorld=null, long nextMs=0,
            float[] presence=null)
        {
            if (width <= 0 || height <= 0 || image?.Length != 33 || world?.Length != 33 ||
                visibility?.Length != 33 || (presence!=null && presence.Length!=33))
                throw new ArgumentException("Expected a 33-point pose and positive image dimensions.");
            float ratio = (float)width / height;
            long dt = ms - last;
            bool restart = history > 0 && (dt <= 0 || dt > 230 || aspect != ratio || sides != CorrectSides);
            aspect = ratio;
            float torso = XY((image[11]+image[12]-image[23]-image[24])*.5f).magnitude;
            if (history > 0 && XY(Center(image)-Center(previous)).magnitude > 1.5f*Mathf.Max(scale,torso))
                restart = true;
            if (restart) Reset();
            sides = CorrectSides;
            var q = new PoseQuality { TrackBreak = restart, TorsoHeightRatio = torso,
                SmallTorso = MinTorsoRatio > 0 && torso < MinTorsoRatio };
            // 実際の横向きでは3D肩幅が残る。両方が潰れた瞬間だけ前回の出力を保ち、時刻も進めない。
            // A real profile retains 3D shoulder width. Hold from the last accepted time only.
            if (CorrectSides && HoldCollapsedPose && history > 0 && dt <= 150 && torso > .01f && Collapsed(image,world,torso))
            {
                q.PoseHeld = true;
                q.Swaps = previousSwaps;
                return q;
            }
            Array.Copy(image, Image, 33);
            Array.Copy(world, World, 33);
            Array.Copy(visibility, Visibility, 33);
            if (presence==null) Array.Fill(Presence,-1f);
            else Array.Copy(presence, Presence, 33);
            if (CorrectSides)
            {
                Vector2 shoulders = Pair(11), hips = Pair(23);
                // 横向きが続く間は、回転前の左右判定だけを解除する。
                // Release only the side reference during a sustained profile, without lookahead.
                if (IsProfile(shoulders, hips, torso))
                {
                    if (profileSince < 0) profileSince = ms;
                    if (ms - profileSince >= 60) identity.Reset();
                }
                else profileSince = -1;
                q.Swaps = identity.Update(shoulders,hips,Pair(25),Pair(27),ms);
                q.AbruptSwaps = AbruptSwaps(q.Swaps,shoulders,hips,torso,dt);
                previousSwaps = q.Swaps;
                for (int i=11; i<33; i+=2)
                {
                    if ((q.Swaps & (i<23 ? 1 : 2)) == 0) continue;
                    (Image[i],Image[i+1]) = (Image[i+1],Image[i]);
                    (World[i],World[i+1]) = (World[i+1],World[i]);
                    (Visibility[i],Visibility[i+1]) = (Visibility[i+1],Visibility[i]);
                    (Presence[i],Presence[i+1]) = (Presence[i+1],Presence[i]);
                }
            }
            reliability.Update(Image,Visibility,Presence,aspect,ms);
            if (DetectHandOverlap) CheckHands(ms,Mathf.Max(.08f,torso),ref q);
            else exitTime[0]=exitTime[1]=-1;
            if (history > 0)
            {
                float seconds = dt*.001f;
                bool confirm = CorrectJumps && nextImage?.Length==33 && nextWorld?.Length==33 &&
                    nextMs>ms && nextMs-ms<=230 && nextMs-ms<=dt*3 && dt<=(nextMs-ms)*3 &&
                    XY(Center(nextImage)-Center(Image)).magnitude < scale*.6f;
                float t = confirm ? (float)dt/(nextMs-last) : 0;
                foreach (int root in Roots)
                {
                    int pair = root<23 ? 11 : 23;
                    bool aligned = confirm && Vector2.Dot(Pair(pair),XY(nextImage[pair]-nextImage[pair+1]))>0;
                    CheckJoint(root+2, seconds, ref q, nextImage, nextWorld, aligned ? t : 0);
                    CheckJoint(root+4, seconds, ref q, nextImage, nextWorld, aligned ? t : 0);
                }
            }
            Array.Copy(Image, previous, 33);
            Array.Copy(World, previousWorld, 33);
            scale = Mathf.Max(.08f,torso);
            last = ms;
            history = Mathf.Min(3,history+1);
            return q;
        }

        static float Margin(Vector3 p) =>
            Mathf.Min(Mathf.Min(p.x,1-p.x),Mathf.Min(p.y,1-p.y));

        // 手同士が実際に触れる動きと、画面外から戻った手の重複検出を区別する。
        // Checks whether an apparent hand contact is a duplicate detection after a frame exit.
        void CheckHands(long ms,float torso,ref PoseQuality q)
        {
            for (int hand=0;hand<2;hand++)
            {
                int wrist=15+hand;
                float margin=Margin(Image[wrist]);
                int outside=0;
                for (int j=wrist+2;j<=22;j+=2)
                    if (Margin(Image[j])<0) outside++;
                if (margin<0 || (margin<.04f && outside>=2))
                {
                    exitTime[hand]=ms;
                    q.Edge |= 1u<<wrist;
                    // LandmarkReliability already tapers image-edge observations.
                }
            }
            if (history==0 || Pair(15).magnitude>.22f*torso) return;
            // Contact alone is legitimate. Look for a unilateral reappearance
            // near a stationary hand shortly after the other hand went offscreen.
            for (int hand=0;hand<2;hand++)
            {
                int wrist=15+hand, other=16-hand;
                if (exitTime[hand]<0 || ms-exitTime[hand]>180 ||
                    (exitTime[1-hand]>=0 && ms-exitTime[1-hand]<=180)) continue;
                float move=XY(Image[wrist]-previous[wrist]).magnitude;
                float slow=XY(Image[other]-previous[other]).magnitude;
                if (move<.24f*torso || move<2*slow || slow>.18f*torso) continue;
                if (Pair(13).magnitude>.35f*torso) continue;
                q.Overlap |= 1u<<wrist;
                Reliability[wrist]=Mathf.Min(Reliability[wrist],.08f);
                int elbow=wrist-2;
                if (XY(Image[elbow]-previous[elbow]).magnitude>.24f*torso)
                {
                    q.Overlap |= 1u<<elbow;
                    Reliability[elbow]=Mathf.Min(Reliability[elbow],.30f);
                }
            }
        }

        // 親関節に対する急な変位を検出し、次の観測で復帰を確認できた場合に補間を検討する。
        // Flags abrupt motion relative to the parent and considers interpolation when the next observation confirms a return.
        void CheckJoint(int i, float dt, ref PoseQuality q, Vector3[] next, Vector3[] nextWorld, float t)
        {
            int parent = i-2;
            uint bit = 1u << i;
            Vector3 old = previous[i]-previous[parent];
            Vector3 bone = Image[i]-Image[parent];
            Vector2 change = XY(bone-old);
            float distance = change.magnitude;
            // Relative displacement removes movement shared with the parent.
            // Allow larger steps at lower input rates and during fast continuous motion.
            float limit = Mathf.Max(scale*(.20f+4f*dt), 1.6f*speed[i]*dt);
            if (history >= 3 && distance > limit && (change-velocity[i]*dt).magnitude > limit)
            {
                q.Jumps |= bit;
                // In a kick the knee can catch up while the ankle stays high.
                // Require a return in the torso frame as well as the parent frame.
                if (t>0 && (q.Overlap&bit)==0 && ReturnsToTorsoTrack(i,next) &&
                    XY(next[i]-next[parent]-old).magnitude < .45f*distance &&
                    (distance > scale*.55f || XY(bone).magnitude > 1.22f*scale || Reliability[i]<.4f))
                {
                    q.Corrected |= bit;
                    Vector3 before = Image[i], beforeWorld = World[i];
                    var blended = Vector3.Lerp(old,next[i]-next[parent],t);
                    Image[i] = Image[parent]+blended;
                    World[i] = World[parent]+Vector3.Lerp(previousWorld[i]-previousWorld[parent],nextWorld[i]-nextWorld[parent],t);
                    if (i==15 || i==16 || i==27 || i==28)
                        for (int j=i+2; j<(i<17 ? 23 : 33); j+=2)
                        {
                            Image[j] += Image[i]-before;
                            World[j] += World[i]-beforeWorld;
                        }
                    Reliability[i] = Mathf.Min(.65f,Reliability[i]);
                    change = XY(blended-old);
                    distance = change.magnitude;
                }
            }
            velocity[i] = change/dt;
            speed[i] = Mathf.Lerp(speed[i],distance/dt,.45f);
        }

        // 体幹基準でも元の軌跡に戻るか確認し、蹴りなどを誤補正しにくくする。
        // Checks the return in torso space to avoid correcting genuine movements such as kicks.
        bool ReturnsToTorsoTrack(int i, Vector3[] next)
        {
            var start = previous[i]-Center(previous);
            float step = XY(Image[i]-Center(Image)-start).magnitude;
            return step > .22f*scale && XY(next[i]-Center(next)-start).magnitude < .6f*step;
        }
    }
}
