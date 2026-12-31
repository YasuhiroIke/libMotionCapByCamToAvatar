using System;
using UnityEngine;

namespace LibMotionCap
{
    public enum BoneProfile { MakeHuman, Estimated }
    public enum DepthMode { XYWithZ, XY }
    public enum NeutralMode { Off, Rest, Pitch }
    public enum InterpolationMode { None, Quick, Smooth }
    public enum TrackingState { Initializing, Searching, Tracking, Holding, Lost, Recovering }

    [Serializable]
    public struct MotionSettings
    {
        public BoneProfile BoneProfile;
        public DepthMode DepthMode;
        public NeutralMode Neutral;
        public RootMotionMode RootMotion;
        public InterpolationMode Interpolation;
        public bool Stance, Smoothing, Perspective;
        public bool CorrectSides, CorrectJumps, HoldCollapsedPose, DetectHandOverlap;
        public PoseCamera Camera;
        public int HoldMissingMs, LostAfterMs;

        public static MotionSettings Default => new MotionSettings {
            Neutral=NeutralMode.Rest, Stance=true, Smoothing=true, Interpolation=InterpolationMode.Smooth,
            CorrectSides=true, CorrectJumps=true, HoldCollapsedPose=true, DetectHandOverlap=true,
            HoldMissingMs=150, LostAfterMs=500
        };
    }

    // 正立後の寸法。配列は入力元から借り、Push でコピーする。
    // Upright dimensions. Landmark buffers are borrowed until Push copies them.
    public struct PoseFrame
    {
        public long TimestampMs;
        public int Width, Height;
        public bool Detected;
        public Vector3[] ImagePoints, WorldPoints;
        public float[] Visibility, Presence;
    }

    public struct TrackingInfo
    {
        public TrackingState State;
        public long LastDetectedMs, LastAcceptedMs;
        public bool NeutralReady, RootReady;
        public PoseQuality Quality;
    }

    // RootOffset は身長単位。HumanPose.muscles は呼び出し側の再利用バッファ。
    // RootOffset is in body heights. The caller owns the reusable muscle buffer.
    public struct MotionPose
    {
        public HumanPose HumanPose;
        public Vector3 RootOffset;
        public RootMotionMode RootMode;
        public bool RootReady;
        public long TimestampMs;
        public TrackingState State;
        public PoseQuality Quality;
        public FootObservation Feet;
    }

    public struct FootObservation
    {
        public Vector2 Left, Right;
        public bool LeftVisible, RightVisible;
        public float Scale;
        public PoseHistory.Break Change;
    }
}
