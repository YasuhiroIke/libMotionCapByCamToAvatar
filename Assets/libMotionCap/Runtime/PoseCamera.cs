using UnityEngine;

namespace LibMotionCap
{
    // Coordinates in image heights around the principal point, +Y up, +Z away.
    // Each chain uses its own root distance as the reference depth.
    public readonly struct PoseCamera
    {
        public readonly float InverseFocal, Elevation;
        /// <summary>
        /// 垂直画角と仰角を度で指定する。画角がゼロなら平行投影を使う。
        /// <para>Takes vertical field of view and elevation in degrees. Zero field of view selects orthographic projection.</para>
        /// </summary>
        public PoseCamera(float verticalFov, float elevation)
        {
            InverseFocal=2*Mathf.Tan(Mathf.Clamp(verticalFov,0,120)*.5f*Mathf.Deg2Rad);
            Elevation=Mathf.Clamp(elevation,-80,80);
        }
        public Quaternion ToCamera => Quaternion.AngleAxis(Elevation,Vector3.right);
        /// <summary>
        /// カメラの仰角を打ち消し、水平基準のベクトルに戻す。
        /// <para>Removes camera elevation to express a vector in the level frame.</para>
        /// </summary>
        public Vector3 Level(Vector3 v) => Quaternion.Inverse(ToCamera)*v;
        /// <summary>
        /// 根元からの3次元変位を、画像の高さを単位とする画像座標に投影する。
        /// <para>Projects a 3D offset from the root into image-height units.</para>
        /// </summary>
        public Vector2 Project(Vector2 root, Vector3 offset) =>
            (root+(Vector2)offset)/Mathf.Max(.01f,1+InverseFocal*offset.z);
    }

    // One tracker per extremity. A coordinate past a border only tells us
    // which half-plane to prefer. Never extrapolate from extrapolated points.
    public sealed class FrameExit
    {
        long last=-1, exit=-1;
        Vector2 point, speed, side;

        // Returns the outward signs of constrained axes. Target is an absolute
        // image point, with the unconstrained axis following the recent track.
        /// <summary>
        /// 画面外に出た軸の向きを返す。拘束しない軸の目標位置は直近の軌跡から求める。
        /// <para>Returns outward signs for constrained axes and uses recent motion to target the free axis.</para>
        /// </summary>
        public Vector2 Update(Vector2 p,float aspect,float reliability,long ms,out Vector2 target)
        {
            var half=new Vector2(.5f*aspect,.5f);
            var outside=new Vector2(Mathf.Abs(p.x)>half.x ? Mathf.Sign(p.x):0,
                                    Mathf.Abs(p.y)>half.y ? Mathf.Sign(p.y):0);
            bool recent=last>=0 && ms>last && ms-last<=230;
            if(exit>=0 && (ms<exit || ms-exit>150)) exit=-1;
            if(outside!=Vector2.zero)
            {
                side=outside;
                exit=ms;
            }
            else if(exit<0 || reliability>=.5f || !recent)
            {
                speed=recent ? Vector2.ClampMagnitude((p-point)/(ms-last),.003f) : Vector2.zero;
                point=target=p;
                last=ms;
                exit=-1;
                return Vector2.zero;
            }
            target=recent ? point+speed*Mathf.Min(100,ms-last) : p;
            target.x=side.x!=0 ? side.x*half.x : Mathf.Clamp(target.x,-half.x,half.x);
            target.y=side.y!=0 ? side.y*half.y : Mathf.Clamp(target.y,-half.y,half.y);
            return side;
        }
    }
}
