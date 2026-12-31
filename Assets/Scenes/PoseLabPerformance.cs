using System;
using LibMotionCap;
using UnityEngine;

// ライブ入力1件あたりのメインスレッド経過時間。GPU の描画時間は含まない。
// Amortize main-thread work over camera samples, including intervening avatar updates.
internal sealed class PoseLabPerformance
{
    double start, camera, inference, diagnostic, solve, avatar, prepare, jpeg, json, write;
    double readPixels, orient, setPixels, apply;
    internal string CameraInfo { get; set; }
    int samples, avatarMode;
    PoseModelVariant model;
    bool recording;

    // 次の入力開始を区切りにして、前の入力の LateUpdate まで集計する。
    // Close the previous window after its final LateUpdate, before counting this input.
    internal void BeginFrame(double now, PoseModelVariant current, bool rec, int mode)
    {
        if (samples > 0 && (now - start >= 2 || model != current || recording != rec || avatarMode != mode))
            Finish(now);
        if (samples == 0)
        {
            start = now;
            model = current;
            recording = rec;
            avatarMode = mode;
        }
        samples++;
    }

    internal void AddInput(CameraFrames source,double read, double detect, double correction, PoseRecording session)
    {
        readPixels+=source.ReadSeconds;
        orient+=source.OrientSeconds;
        setPixels+=source.SetSeconds;
        apply+=source.ApplySeconds;
        camera += read;
        inference += detect;
        diagnostic += correction;
        if (session == null) return;
        prepare += session.PrepareSeconds;
        jpeg += session.JpegSeconds;
        json += session.JsonSeconds;
        write += session.WriteSeconds;
    }

    internal void AddAvatar(double total, double solver)
    {
        if (samples == 0) return;
        solve += solver;
        avatar += total - solver;
    }

    // 短すぎる区間は捨て、録画・モデル切替前後の時間を混ぜない。
    // Ignore very short windows and never carry timings across mode changes.
    internal void Finish(double now)
    {
        double elapsed = now - start;
        if (samples >= 2 && elapsed >= .25)
        {
            double ms = 1000.0 / samples;
            string rig = HumanPreview.ModeName(avatarMode);
            Debug.Log(FormattableString.Invariant(
                $"PoseLab: Perf {model} REC={(recording ? "ON" : "OFF")} Rig={rig} FPS={samples/elapsed:F2} n={samples} ms/input Camera={camera*ms:F2} Read={readPixels*ms:F2} Orient={orient*ms:F2} Set={setPixels*ms:F2} Apply={apply*ms:F2} Inference={inference*ms:F2} Diagnostic={diagnostic*ms:F2} Solve={solve*ms:F2} Avatar={avatar*ms:F2} Prep={prepare*ms:F2} JPEG={jpeg*ms:F2} JSON={json*ms:F2} Write={write*ms:F2} Record={(prepare+jpeg+json+write)*ms:F2} {CameraInfo}"));
        }
        samples = 0;
        readPixels = orient = setPixels = apply = 0;
        camera = inference = diagnostic = solve = avatar = prepare = jpeg = json = write = 0;
    }
}
