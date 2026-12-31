using UnityEngine;

namespace LibMotionCap
{
    // A session-local pitch reference, not a full camera or bone-length calibration.
    public sealed class StandingPitch
    {
        public bool Measuring { get; private set; }
        public bool Ready { get; private set; }
        public float Degrees { get; private set; }
        public float Progress { get; private set; }
        public Quaternion Correction => Quaternion.AngleAxis(Degrees, Vector3.right);
        float mean;
        int count;
        long start, last;

        /// <summary>
        /// 直立時の傾きの計測を開始する。
        /// <para>Starts measuring pitch in an upright pose.</para>
        /// </summary>
        public void Begin()
        {
            Measuring = true;
            RestartWindow();
        }

        /// <summary>
        /// 確定した補正角を残し、計測中の集計だけをやり直す。
        /// <para>Restarts accumulation while retaining the last confirmed correction.</para>
        /// </summary>
        public void RestartWindow()
        {
            mean = Progress = 0;
            count = 0;
        }

        /// <summary>
        /// 肩と腰の観測が十分なら、体幹を直立に戻す角度を度で返す。
        /// <para>Returns the correction in degrees when shoulder and hip observations support a pitch estimate.</para>
        /// </summary>
        public static bool TryMeasure(Vector3[] p, float[] reliability, out float degrees)
        {
            Vector3 axis = (p[11] + p[12] - p[23] - p[24]) * .5f;
            degrees = Mathf.Atan2(-axis.z, axis.y) * Mathf.Rad2Deg;
            return axis.y > .1f && reliability[11] >= .65f && reliability[12] >= .65f &&
                   reliability[23] >= .65f && reliability[24] >= .65f;
        }

        /// <summary>
        /// 安定した観測が1.5秒以上かつ10点以上続くと、平均角を補正値に採用する。
        /// <para>Commits the mean pitch after at least ten stable samples spanning 1.5 seconds or more.</para>
        /// </summary>
        public void Sample(float degrees, long timeMs)
        {
            if (!Measuring) return;
            if (timeMs - last > 400 || Mathf.Abs(degrees - mean) > 5) RestartWindow();
            if (count == 0) start = timeMs;
            last = timeMs;
            mean += (degrees - mean) / ++count;
            Progress = Mathf.Min(1f, Mathf.Min((timeMs - start) / 1500f, count / 10f));
            if (Progress < 1) return;
            Degrees = mean;
            Measuring = false;
            Ready = true;
        }
    }
}
