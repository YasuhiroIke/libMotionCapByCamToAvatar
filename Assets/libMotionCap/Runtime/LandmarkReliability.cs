using UnityEngine;

namespace LibMotionCap
{
    // Heuristic XY observation weights, not calibrated probabilities. One per stream.
    public sealed class LandmarkReliability
    {
        public float[] Values { get; } = new float[33];
        readonly Vector2[] relative = new Vector2[33];
        long last = -1;

        /// <summary>
        /// 次の観測を直前の人物や映像と比較しないようにする。
        /// <para>Starts a new track without comparing it with the previous one.</para>
        /// </summary>
        public void Reset() => last = -1;

        /// <summary>
        /// 可視性、存在度、画面端までの距離、動きの連続性を組み合わせる。返り値は XY 観測の重みで、正解確率ではない。
        /// <para>Combines visibility, presence, edge distance and continuity into an XY weight. The weight is not a calibrated probability.</para>
        /// </summary>
        public static float Observation(Vector3 p, float visibility, float presence = -1, float continuity = 0)
        {
            float edge = Mathf.Min(Mathf.Min(p.x,1-p.x),Mathf.Min(p.y,1-p.y));
            float inFrame = Mathf.Lerp(.08f,1,Mathf.InverseLerp(0,.04f,edge));
            float present = presence < 0 ? 1 : Mathf.Lerp(.1f,1,Mathf.Clamp01(presence));
            // A hidden landmark can still be useful. Never grant high weight
            // to a discontinuous coordinate just because it looks visible.
            float seen = visibility < 0 ? .5f : Mathf.Clamp01(visibility);
            float weight = .06f + .74f*seen + .20f*Mathf.Clamp01(continuity);
            return weight*inFrame*present;
        }

        /// <summary>
        /// 親関節や体幹に対する相対移動を調べ、急に飛んだ点の重みを下げて Values を更新する。
        /// <para>Updates Values by downweighting jumps relative to the parent joint or torso.</para>
        /// </summary>
        public void Update(Vector3[] image, float[] visibility, float[] presence, float aspect, long ms)
        {
            Vector2 P(int i) => new Vector2(image[i].x*aspect,image[i].y);
            Vector2 hips=(P(23)+P(24))*.5f, shoulders=(P(11)+P(12))*.5f;
            float size=Mathf.Max(.08f,(hips-shoulders).magnitude);
            float bound=Mathf.Max(size,(P(11)-P(12)).magnitude);
            float dt=(ms-last)*.001f;
            bool recent=last>=0 && dt>0 && dt<=.23f;
            for (int i=0;i<33;i++)
            {
                bool limb=(i>=13 && i<=16) || (i>=25 && i<=28);
                var offset=P(i)-(limb ? P(i-2) : (hips+shoulders)*.5f);
                float step=(offset-relative[i]).magnitude/size;
                float jump=recent ? Mathf.InverseLerp(.24f+4*dt,.75f+8*dt,step) : 0;
                float stable=recent ? Mathf.InverseLerp(.32f+dt,.04f,step) : 0;
                float score=Observation(image[i],visibility[i],presence?[i] ?? -1,stable);
                // A foreshortened torso cannot bound limb lengths on its own.
                if (limb) score*=Mathf.Lerp(1,.18f,Mathf.InverseLerp(1.3f,2f,offset.magnitude/bound));
                Values[i]=score*(1-.8f*jump);
                relative[i]=offset;
            }
            last=ms;
        }
    }
}
