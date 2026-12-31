using UnityEngine;

namespace LibMotionCap
{
    public enum RootMotionMode { InPlace, Horizontal, GroundPlane, Full, TorsoX }

    /// <summary>
    /// 固定カメラの腰中心の変位を身長単位で推定する。右が +X、上が +Y、カメラ側が +Z。
    /// <para>Estimates hip displacement in body heights from a stationary camera.
    /// +X is image right, +Y up and +Z toward the camera. Use one instance per stream.</para>
    /// </summary>
    public sealed class HipMotion
    {
        readonly BodyProjectionScale projection = new BodyProjectionScale();
        readonly PoseHistory history = new PoseHistory();
        Vector3 origin, offset;
        float scale;
        long last = -1;
        long candidateSince = -1;
        Vector2 candidateHip;
        Vector2 previousHip;
        float previousTorso;
        public bool Ready => last>=0;

        // 次の有効な入力を原点にする。 / Recenter on the next usable sample.
        public void Reset()
        {
            projection.Reset();
            offset = default;
            last = -1;
            candidateSince = -1;
        }

        /// <summary>
        /// 検出時に正規化画像座標を渡す。画角が不明な場合は奥行き推定に垂直50度を仮定する。
        /// <para>Pass normalized image landmarks on detections. Depth assumes a 50° vertical
        /// field of view when the lens is unspecified. Reset after changing cameras or subjects.</para>
        /// </summary>
        public Vector3 Update(Vector3[] image, int width, int height, long ms, PoseCamera camera)
        {
            float aspect = (float)width / height;
            Vector2 Point(int i) => new Vector2((image[i].x-.5f)*aspect, .5f-image[i].y);
            float Leg(int i)
            {
                var ankle = image[i+4];
                if (ankle.x<0 || ankle.x>1 || ankle.y<0 || ankle.y>1) return 0;
                return Vector2.Distance(Point(i),Point(i+2)) + Vector2.Distance(Point(i+2),Point(i+4));
            }

            var hip = (Point(23)+Point(24))*.5f;
            var spine = (Point(11)+Point(12))*.5f-hip;
            float torso = spine.magnitude;
            if (!(torso>.06f)) { candidateSince=-1; return offset; }
            var change = history.Update(image,width,height,ms,last<0 && candidateSince<0);
            if (change==PoseHistory.Break.Subject || change==PoseHistory.Break.Projection) Reset();
            // 位置と縮尺が同時に飛んだら再捕捉。 / Reacquire on a simultaneous position and scale jump.
            float larger = Mathf.Max(previousTorso,torso);
            if (Ready && larger>1.25f*Mathf.Min(previousTorso,torso) &&
                Vector2.Distance(previousHip,hip)>.6f*larger) Reset();
            previousTorso=torso;
            previousHip=hip;
            float left = Leg(23), right = Leg(24);
            if (last<0)
            {
                // 原点の取得時だけ立位を要求。 / Require standing only while acquiring the origin.
                if (spine.y<.8f*torso || Mathf.Min(left,right)<=0 ||
                    hip.y-Mathf.Max(Point(27).y,Point(28).y)<1.3f*torso)
                {
                    candidateSince=-1;
                    return offset;
                }
                if (candidateSince<0 || Vector2.Distance(candidateHip,hip)>.25f*torso)
                {
                    candidateSince=ms;
                    candidateHip=hip;
                }
                if (ms-candidateSince<180) return offset;
            }

            // 距離は投影身長の逆数に比例する。短い遮蔽での急なズームを抑える。
            // Inverse apparent height tracks distance. Limit zoom during brief occlusions.
            float apparent = projection.Update(torso,left,right,ms);
            float dt = (ms-last)*.001f;
            if (last<0) scale = apparent;
            else if (Mathf.Max(left,right)>.12f)
                scale = Mathf.MoveTowards(scale,apparent,scale*.65f*dt);
            float focal = camera.InverseFocal>0 ? 1f/camera.InverseFocal : 1f/new PoseCamera(50,0).InverseFocal;
            var position = new Vector3(hip.x,hip.y,focal)/scale;
            if (last<0) origin = position;
            var target = camera.Level(position-origin);
            target.z = -target.z;
            offset = Vector3.Lerp(offset,target,1-Mathf.Exp(-dt/.075f));
            last = ms;
            return offset;
        }

        // 表示する移動軸を選ぶ。 / Select translation axes independently of tracking history.
        public static Vector3 Select(Vector3 offset, RootMotionMode mode)
        {
            switch (mode)
            {
                case RootMotionMode.TorsoX: // Supply the lateral estimate from TorsoMotion.
                case RootMotionMode.Horizontal: return new Vector3(offset.x,0,0);
                case RootMotionMode.GroundPlane: return new Vector3(offset.x,0,offset.z);
                case RootMotionMode.Full: return offset;
                default: return default;
            }
        }
    }
}
