using UnityEngine;

namespace LibMotionCap
{
    /// <summary>
    /// 固定カメラ用。直立時の胴長で縮尺を固定し、足が見えなくても腰の左右移動を推定する。
    /// Estimate lateral displacement in body heights at a fixed distance, without ankle observations.
    /// </summary>
    public sealed class TorsoMotion
    {
        readonly PoseHistory history = new PoseHistory();
        long last = -1, since = -1;
        float origin, scale, offset;
        public bool Ready { get; private set; }

        // 基準を取り直す。 / Reacquire the origin from the next steady upright interval.
        public void Reset()
        {
            last = since = -1;
            Ready = false;
            offset = 0;
        }

        // 正規化画像座標を入力し、画像右を正とする変位を身長単位で返す。
        // Use normalized image points. Positive X is image right. Check Ready before use.
        public float Update(Vector3[] image, float[] visibility, int width, int height, long ms)
        {
            if (last >= 0 && (ms <= last || ms - last > 500)) Reset();
            bool InView(int i)
            {
                var p = image[i];
                return p.x > 0 && p.x < 1 && p.y > 0 && p.y < .97f &&
                    (visibility == null || visibility[i] < 0 || visibility[i] >= .5f);
            }
            if (!InView(11) || !InView(12) || !InView(23) || !InView(24))
            {
                since = -1;
                return offset;
            }
            float aspect = (float)width / height;
            var hip = (image[23] + image[24]) * .5f;
            var spine = hip - (image[11] + image[12]) * .5f;
            float torso = new Vector2(spine.x * aspect, spine.y).magnitude;
            float x = hip.x * aspect;
            var change = history.Update(image, width, height, ms, last < 0);
            if (change == PoseHistory.Break.Subject || change == PoseHistory.Break.Projection)
            {
                Ready = false;
                since = -1;
                offset = 0;
            }
            float dt = (ms - last) * .001f;
            last = ms;
            if (!Ready)
            {
                // 画面下端に張り付いた腰や、前屈中の姿勢を原点にしない。
                // Exclude clipped hips and require the head above the shoulders at startup.
                if (!(torso > .08f && spine.y > .9f * torso &&
                    Mathf.Max(image[23].y, image[24].y) < .85f &&
                    image[0].y < hip.y - spine.y - .20f * torso))
                {
                    since = -1;
                    return 0;
                }
                if (since < 0 || Mathf.Abs(x - origin) > .12f * torso || Mathf.Abs(torso - scale) > .12f * torso)
                {
                    since = ms;
                    origin = x;
                    scale = torso;
                }
                else
                {
                    origin = Mathf.Lerp(origin, x, .25f);
                    scale = Mathf.Lerp(scale, torso, .25f);
                    Ready = ms - since >= 500;
                }
                return 0;
            }
            // 前屈による縮尺変化を左右の動きに混ぜない。 / Keep bends from changing lateral gain.
            float target = (x - origin) * StandardBodyProfile.Torso / scale;
            offset = Mathf.Lerp(offset, target, 1 - Mathf.Exp(-dt / .075f));
            return offset;
        }
    }
}
