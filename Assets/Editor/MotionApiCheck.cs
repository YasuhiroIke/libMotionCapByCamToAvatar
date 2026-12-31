using System;
using LibMotionCap;
using UnityEditor;
using UnityEngine;

// 録画やカメラを使わず、ライブ用 API の境界を確認する。
// Exercise live API contracts without a camera or a private recording.
public static class MotionApiCheck
{
    static void Require(bool condition,string message)
    {
        if(!condition) throw new InvalidOperationException("Motion API: "+message);
    }

    static PoseFrame Standing()
    {
        var image=new Vector3[33];
        var world=new Vector3[33];
        var visibility=new float[33];
        Array.Fill(visibility,1f);
        Array.Fill(image,new Vector3(.5f,.12f,0));
        void Pair(int i,float half,float y)
        {
            image[i]=new Vector3(.5f+half,y,0);
            image[i+1]=new Vector3(.5f-half,y,0);
        }
        Pair(7,.035f,.12f);
        Pair(11,.09f,.24f);
        Pair(13,.11f,.38f);
        Pair(15,.13f,.51f);
        Pair(23,.055f,.51f);
        Pair(25,.06f,.72f);
        Pair(27,.065f,.93f);
        for(int i=0;i<33;i++) world[i]=new Vector3(image[i].x-.5f,.51f-image[i].y,0)*2;
        return new PoseFrame { Width=640, Height=640, Detected=true,
            ImagePoints=image, WorldPoints=world, Visibility=visibility };
    }

    [MenuItem("Tools/PoseLab/Check Motion API")]
    public static void Run()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Run this check outside Play mode.");
        using var solver=new MotionSolver();
        int events=0;
        solver.StateChanged+=_=>events++;
        solver.Tick(0);
        Require(solver.State==TrackingState.Searching,"search");
        var frame=Standing();
        for(int i=0;i<=20;i++)
        {
            frame.TimestampMs=i*100;
            solver.Push(frame);
        }
        MotionPose pose=default;
        Require(solver.State==TrackingState.Tracking && solver.Evaluate(2030,ref pose),"pose");
        var value=pose.HumanPose.muscles[0];
        pose.HumanPose.muscles[0]=111;
        Require(solver.Evaluate(2030,ref pose) && pose.HumanPose.muscles[0]==value,"buffer ownership");
        var root=new GameObject("Motion API check");
        Avatar avatar=null;
        try
        {
            var map=new Transform[(int)HumanBodyBones.LastBone];
            avatar=HumanoidPoseSource.BuildRig(root.transform,map);
            var animator=root.AddComponent<Animator>();
            animator.avatar=avatar;
            animator.Rebind();
            using var driver=new HumanoidDriver(animator);
            Require(driver.Apply(solver,2030) && driver.Apply(pose),"Humanoid");
            solver.Push(new PoseFrame { TimestampMs=2100 });
            Require(solver.State==TrackingState.Holding && solver.TryGetPose(ref pose),"short loss");
            solver.Tick(2160);
            Require(solver.State==TrackingState.Lost && !driver.Apply(solver,2160),"loss");
            frame.TimestampMs=2200;
            solver.Push(frame);
            Require(solver.State==TrackingState.Recovering,"recovery");
            frame.TimestampMs=2300;
            solver.Push(frame);
            Require(solver.State==TrackingState.Tracking,"resume");
            solver.Tick(2801);
            Require(solver.State==TrackingState.Lost,"stalled camera");
            solver.Reset();
            Require(events>=7 && solver.State==TrackingState.Initializing && !solver.TryGetPose(ref pose),"reset");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
            if(avatar) UnityEngine.Object.DestroyImmediate(avatar);
        }
        Debug.Log("PoseLab: Motion API check passed");
    }
}
