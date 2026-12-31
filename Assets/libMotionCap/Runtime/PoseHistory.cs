using UnityEngine;

namespace LibMotionCap
{
    // Call only on detected frames. A caller with a tracker ID can flag a
    // replacement explicitly even if both people occupy the same pixels.
    public sealed class PoseHistory
    {
        public enum Break { None, Motion, Projection, Subject }
        long last = -1;
        int width, height;
        Vector2 center;
        float size;

        /// <summary>
        /// 検出時に呼び出し、時間差や体格の急変から破棄すべき履歴の範囲を返す。人物交代が既知なら replaced を指定する。
        /// <para>Call on detections to classify history resets by elapsed time and scale changes. Set replaced for a known subject change.</para>
        /// </summary>
        public Break Update(Vector3[] p, int w, int h, long ms, bool replaced=false)
        {
            Vector2 XY(Vector3 v) => new Vector2(v.x*w/h,v.y);
            var current = XY((p[11]+p[12]+p[23]+p[24])*.25f);
            float torso = Mathf.Max(.08f,XY((p[11]+p[12]-p[23]-p[24])*.5f).magnitude);
            long gap = ms-last;
            float ratio = torso/Mathf.Max(.08f,size);
            var change = Break.None;
            if (replaced || last<0 || w!=width || h!=height || gap<=0 || gap>500 ||
                Vector2.Distance(current,center)>1.5f*Mathf.Max(size,torso))
                change = Break.Subject;
            else if (ratio>1.7f || ratio<1/1.7f || gap>300)
                change = Break.Projection;
            else if (gap>230) change = Break.Motion;
            width=w;
            height=h;
            last=ms;
            center=current;
            size=torso;
            return change;
        }
    }
}
