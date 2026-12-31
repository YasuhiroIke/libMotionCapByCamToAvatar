using UnityEngine;

namespace LibMotionCap
{
    // Shared pose reconstruction. XY is in image heights, Y up. Depth is relative
    // to the pelvis. An optional pitch reference adjusts upper-body depth.
    public class BodyLandmarks
    {
        public readonly Vector3[] Raw = new Vector3[33], Fit = new Vector3[33];
        public readonly float[] Visibility = new float[33];
        public readonly bool[] Valid = new bool[4];
        public readonly float[] RawAngles = new float[4];
        public Vector3 Hip { get; private set; }
        public float Aspect { get; private set; }
        public bool Detected { get; private set; }
        public int Count { get; private set; }
        public bool TorsoSwapped { get; private set; }
        public float Scale { get; private set; }
        PoseCamera camera;
        /// <summary>
        /// 指定した点の比較表示用座標を、生データと補正結果から選ぶ。
        /// <para>Selects raw or corrected coordinates for one landmark in the comparison view.</para>
        /// </summary>
        public Vector3 OnView(int i,bool fit) => camera.Level((fit ? Fit[i] : Raw[i])-Hip);

        // Corrected joint indices follow anatomical order. Map raw points into
        // that same order so their positions stay unchanged even on an L/R swap.
        /// <summary>
        /// 同じフレームの生座標と四肢の推定結果を、正面と側面で比較できる共通の縮尺にまとめる。
        /// <para>Combines raw landmarks and solved limbs at a shared scale for front and side views.</para>
        /// </summary>
        public void Reconstruct(LandmarkSample input, LimbPipeline.Estimate[,] comparison, int frame, PoseCamera projection, bool assisted)
        {
            var s = comparison[frame,0].heldPose ?? input;
            Detected = input.detected;
            Count = 0;
            camera = projection;
            int mask = comparison[frame,0].swaps;
            TorsoSwapped = mask==1 || mask==2;
            if (s!=input) mask=0; // Held anchors are already in anatomical order.
            float length = 0, meters = 0;
            for (int k=0; k<4; k++)
            {
                var e = comparison[frame,k];
                Valid[k] = Detected && e.Valid;
                if (!Detected) continue;
                int i = Source(LimbPipeline.Root(k),mask);
                RawAngles[k] = Vector3.Angle(input.world[i]-input.world[i+2],input.world[i+4]-input.world[i+2]);
                if (!Valid[k]) continue;
                Count++;
                meters += Vector3.Distance(s.world[i],s.world[i+2]) + Vector3.Distance(s.world[i+2],s.world[i+4]);
                length += e.baseLength;
            }
            if (!Detected) return;
            Aspect = (float)input.width/input.height;
            // Approximate conversion for the raw World Z overlay only.
            float depthScale = meters>.001f ? length/meters : .5f;
            float hipZ = .5f*(s.world[23].z+s.world[24].z);
            for (int i=0; i<33; i++)
            {
                int j = Source(i,mask);
                var p = s.image[j];
                Raw[i] = Fit[i] = new Vector3((p.x-.5f)*Aspect,.5f-p.y,(s.world[j].z-hipZ)*depthScale);
                Visibility[i] = input.visibility[j];
            }
            Hip = .5f*(Raw[23]+Raw[24]);
            float pitch=comparison[frame,0].pitch;
            if (pitch!=0 || comparison[frame,0].ready)
            {
                // Only change depth. Preserve the original camera projection and
                // move the shoulder anchors together with the head.
                var rotation=Quaternion.AngleAxis(pitch+camera.Elevation,Vector3.right);
                var origin=.5f*(s.world[23]+s.world[24]);
                for(int i=0;i<=22;i++)
                    Fit[i].z=(rotation*(s.world[Source(i,mask)]-origin)).z*depthScale;
            }
            for (int k=0; k<4; k++)
            {
                if (!Valid[k]) continue;
                int i = LimbPipeline.Root(k);
                var e = comparison[frame,k];
                var pose = assisted ? e.assisted : e.xy;
                float scale=1;
                float stance=e.StanceFor(assisted);
                if (stance>0)
                {
                    float reach=((Vector2)(Raw[i+4]-Raw[i])).magnitude;
                    scale=Mathf.Lerp(1,reach/(pose.upper.magnitude+pose.lower.magnitude),stance);
                }
                Fit[i+2] = Fit[i]+pose.upper*scale;
                Fit[i+4] = Fit[i]+pose.Tip*scale;
            }
            // 保持中も生データの崩れを比較できるようにする。
            // Keep the current raw observation visible alongside the held fit.
            if (s!=input)
            {
                float z=.5f*(input.world[23].z+input.world[24].z);
                for(int i=0;i<33;i++)
                {
                    var p=input.image[i];
                    Raw[i]=new Vector3((p.x-.5f)*Aspect,.5f-p.y,(input.world[i].z-z)*depthScale);
                }
            }
            // Use one scale for both views and layers. Leave room for wide reaches.
            Scale = 1;
            for (int i=0; i<=28; i++)
            {
                if (i!=0 && i!=7 && i!=8 && (i<11 || (i>16 && i<23))) continue;
                Include(OnView(i,false));
                Include(OnView(i,true));
            }
        }

        // 左右補正後の関節番号に対応する元の観測番号を返す。
        // Maps a corrected joint index back to its raw observation.
        static int Source(int i,int mask)
        {
            if (i<11 || (mask & (i<23 ? 1 : 2))==0) return i;
            return i%2==0 ? i-1 : i+1;
        }

        void Include(Vector3 p)
        {
            Scale = Mathf.Max(Scale,Mathf.Abs(p.y)*2.1f);
            Scale = Mathf.Max(Scale,Mathf.Max(Mathf.Abs(p.x),Mathf.Abs(p.z))*2.6f);
        }

        /// <summary>
        /// 映像に骨格を重ねるため、指定した点を画像上の位置に変換する。
        /// <para>Maps a landmark to the image for the skeleton overlay.</para>
        /// </summary>
        public Vector2 OnImage(int i,bool fit)
        {
            Vector3 p = fit ? Fit[i] : Raw[i];
            if (fit && camera.InverseFocal>0 && ((i>=13 && i<=16) || (i>=25 && i<=28)))
            {
                int root = (i<23 ? 11 : 23)+(i%2==0 ? 1 : 0);
                p = camera.Project(Fit[root],p-Fit[root]);
            }
            return new Vector2(.5f+p.x/Aspect,.5f-p.y);
        }
    }
}
