using System;
using System.Collections.Generic;
using System.IO;
using LibMotionCap;
using UnityEngine;

// PoseLab only. Keep captures and the diagnostic UI out of the reusable runtime.
[Serializable]
public sealed class PoseSample : LandmarkSample
{
    public string model; // 旧録画では未指定。 / Absent in older recordings.
    public string cameraInfo; // 要求値と実際の向き・サイズ。 / Capture request and actual geometry.
    public int frame, rotation, jpegBytes;
    public long offset;
    public bool mirror, measuring, calibrated, pitchValid;
    public float referenceDeg, pitchDeg, correctedDeg;
}

public sealed class PoseRecording : IDisposable
{
    public static string Root
    {
        get
        {
#if UNITY_EDITOR
            return Path.Combine(Directory.GetParent(Application.dataPath).FullName, "PoseLabRecordings");
#else
            return Path.Combine(Application.persistentDataPath, "PoseLabRecordings");
#endif
        }
    }

    public readonly string Folder;
    public int Count { get; private set; }
    public long Elapsed { get; private set; }
    // 直近の保存フレームの処理時間。 / Timings for the last appended frame only.
    internal double PrepareSeconds, JpegSeconds, JsonSeconds, WriteSeconds;
    FileStream video;
    StreamWriter poses, summary;
    Texture2D upright;
    Color32[] rows;
    long start;

    /// <summary>
    /// 録画ごとに保存先を作り、映像、座標、集計の書き込みを準備する。
    /// <para>Creates a session directory and opens video, landmark and summary outputs.</para>
    /// </summary>
    public PoseRecording()
    {
        Folder = Path.Combine(Root, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
        Directory.CreateDirectory(Folder);
        try
        {
            video = File.Open(Path.Combine(Folder,"camera.mjpeg"), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            poses = File.CreateText(Path.Combine(Folder,"poses.jsonl"));
            summary = File.CreateText(Path.Combine(Folder,"summary.csv"));
            summary.WriteLine("frame,ms,detected,reference_deg,pitch_deg,corrected_deg,visibility_min,l_upper_arm_cm,l_forearm_cm,l_thigh_cm,l_shin_cm,r_upper_arm_cm,r_forearm_cm,r_thigh_cm,r_shin_cm");
        }
        catch { Dispose(); throw; }
    }

    /// <summary>
    /// 画像を JPEG として追記し、時刻とファイル内の位置を同じフレームの姿勢に記録する。
    /// <para>Appends a JPEG and links its timestamp and byte offset to the matching pose.</para>
    /// </summary>
    public void Append(Texture2D texture, long ms, int rotation, bool mirror, PoseTracker tracker,
        bool detected, StandingPitch pitch, bool measured, float lean, int frameRotation=0,
        string cameraInfo=null)
    {
        double begin = Time.realtimeSinceStartupAsDouble;
        bool swap=frameRotation==90 || frameRotation==270;
        int w = swap ? texture.height : texture.width, h = swap ? texture.width : texture.height;
        if (!upright || upright.width != w || upright.height != h)
        {
            ReleaseTexture();
            upright = new Texture2D(w,h,TextureFormat.RGBA32,false);
            rows = new Color32[w*h];
        }
        // CameraFrames stores the top row first. Unity's JPEG encoder expects bottom first.
        var pixels = texture.GetRawTextureData<Color32>();
        // 座標回転モードでも録画は正立。 / Keep JPEGs upright in both modes.
        int stride=texture.width;
        for (int y=0; y<texture.height; ++y)
        {
            if(frameRotation==0)
            {
                Unity.Collections.NativeArray<Color32>.Copy(pixels,y*w,rows,(h-1-y)*w,w);
                continue;
            }
            int dst=frameRotation==90 ? w*h-1-y : frameRotation==270 ? y : (y+1)*w-1;
            int step=frameRotation==90 ? -w : frameRotation==270 ? w : -1;
            for(int x=0;x<stride;x++,dst+=step) rows[dst]=pixels[y*stride+x];
        }
        upright.SetPixels32(rows);
        double prepared = Time.realtimeSinceStartupAsDouble;
        var jpeg = upright.EncodeToJPG(85);
        double encoded = Time.realtimeSinceStartupAsDouble;
        if (Count == 0) start = ms;
        Elapsed = ms - start;
        var sample = new PoseSample {
            frame = Count, ms = Elapsed, width = w, height = h, rotation = rotation, mirror = mirror,
            model = tracker.Model.ToString(), cameraInfo = cameraInfo,
            offset = video.Position, jpegBytes = jpeg.Length, detected = detected,
            image = detected ? tracker.ImagePoints : null, world = detected ? tracker.WorldPoints : null,
            visibility = detected ? tracker.Visibility : null, presence = detected ? tracker.Presence : null,
            measuring = pitch.Measuring,
            calibrated = pitch.Ready, referenceDeg = pitch.Degrees, pitchValid = measured,
            pitchDeg = measured ? lean : 0, correctedDeg = measured ? lean - pitch.Degrees : 0
        };
        string line = JsonUtility.ToJson(sample);
        double serialized = Time.realtimeSinceStartupAsDouble;
        video.Write(jpeg,0,jpeg.Length);
        poses.WriteLine(line);
        WriteSummary(sample);
        if (++Count % 30 == 0) { video.Flush(); poses.Flush(); summary.Flush(); }
        PrepareSeconds = prepared - begin;
        JpegSeconds = encoded - prepared;
        JsonSeconds = serialized - encoded;
        WriteSeconds = Time.realtimeSinceStartupAsDouble - serialized;
    }

    static readonly int[] Pairs = {11,13,13,15,23,25,25,27,12,14,14,16,24,26,26,28};
    // フレーム単位の診断値を CSV に書き出す。
    // Writes per-frame diagnostics to the CSV summary.
    void WriteSummary(PoseSample s)
    {
        void Field(bool valid, float value)
        {
            summary.Write(',');
            if (valid) summary.Write(value.ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
        }
        summary.Write($"{s.frame},{s.ms},{(s.detected ? 1 : 0)}");
        Field(s.calibrated,s.referenceDeg);
        Field(s.pitchValid,s.pitchDeg);
        Field(s.pitchValid && s.calibrated,s.correctedDeg);
        float minimum = 1;
        if (s.detected) foreach (float v in s.visibility) minimum = Mathf.Min(minimum,v);
        Field(s.detected,minimum);
        for (int i=0; i<Pairs.Length; i+=2)
            Field(s.detected,s.detected ? 100*Vector3.Distance(s.world[Pairs[i]],s.world[Pairs[i+1]]) : 0);
        summary.WriteLine();
    }

    // Editor の非再生時は遅延破棄が実行されない。
    // In edit mode the temporary texture must be destroyed immediately.
    void ReleaseTexture()
    {
        if (!upright) return;
        if (Application.isPlaying) UnityEngine.Object.Destroy(upright);
        else UnityEngine.Object.DestroyImmediate(upright);
        upright=null;
    }

    /// <summary>
    /// 録画先のファイルを閉じ、画像変換用のリソースを解放する。
    /// <para>Closes recording files and releases image conversion resources.</para>
    /// </summary>
    public void Dispose()
    {
        ReleaseTexture();
        try { video?.Dispose(); }
        finally { try { poses?.Dispose(); } finally { summary?.Dispose(); } }
    }
}

public sealed class PoseReplay : IDisposable
{
    readonly List<PoseSample> samples = new List<PoseSample>();
    readonly FileStream video;
    public readonly Texture2D Preview;
    public int Count => samples.Count;
    public int Index { get; private set; } = -1;
    public PoseSample Current => samples[Index];
    public PoseComparisonCache Cache { get; private set; }
    public string SourceLabel => Cache.Source==0 && !string.IsNullOrEmpty(Current.model)
        ? "Recorded "+Current.model : Cache.Name;
    public LimbComparison Comparison { get; private set; }
    public bool Standing { get; set; }
    public bool UseMakeHuman { get; set; }
    public bool DetectHandOverlap { get; set; } = true;
    public LimbComparison.Reference Reference { get; set; }
    public PoseCamera Camera { get; set; }
    public bool Offscreen { get; set; }
    public bool CorrectSides { get; set; } = true;
    public bool Lookahead { get; set; } = true;
    /// <summary>
    /// 再生を一時停止し、選択した入力と設定で比較結果を作り直す。
    /// <para>Pauses replay and rebuilds the comparison for the selected input and settings.</para>
    /// </summary>
    public void PrepareComparison(LimbComparison.Mode mode, int fps)
    {
        Playing = false;
        Comparison = new LimbComparison(Cache.Current, mode, fps, Standing, UseMakeHuman, Reference, DetectHandOverlap, Camera, Offscreen, CorrectSides, Lookahead);
    }
    public bool Playing { get; private set; }
    public double PlayheadMs { get; private set; }
    double origin;

    /// <summary>
    /// 録画の姿勢データと映像を開き、先頭フレームを読み込む。
    /// <para>Opens recorded poses and video and loads the first frame.</para>
    /// </summary>
    public PoseReplay(string folder)
    {
        video = File.OpenRead(Path.Combine(folder,"camera.mjpeg"));
        try
        {
            foreach (string line in File.ReadLines(Path.Combine(folder,"poses.jsonl")))
            {
                var s = JsonUtility.FromJson<PoseSample>(line);
                if (s.presence?.Length==0) s.presence=null;
                if (s.presence!=null && s.presence.Length!=33) throw new InvalidDataException("Invalid presence array");
                if (s.frame != samples.Count || s.offset < 0 || s.jpegBytes <= 0 ||
                    s.offset > video.Length - s.jpegBytes || (s.detected &&
                    (s.image?.Length != 33 || s.world?.Length != 33 || s.visibility?.Length != 33)))
                    throw new InvalidDataException("Invalid PoseLab frame");
                samples.Add(s);
            }
            if (Count == 0) throw new InvalidDataException("Empty recording");
            Cache = new PoseComparisonCache(folder,samples);
            Preview = new Texture2D(2,2);
            Seek(0);
        }
        catch { Dispose(); throw; }
    }

    /// <summary>
    /// 再生を止め、指定フレームの画像と時刻に移動する。
    /// <para>Pauses and jumps to the requested frame and timestamp.</para>
    /// </summary>
    public void Seek(int index)
    {
        Playing = false;
        Read(Mathf.Clamp(index,0,Count-1));
        PlayheadMs=Current.ms;
    }

    // 保存されたオフセットから対象フレームの JPEG を読み込む。
    // Loads the requested JPEG at its recorded byte offset.
    void Read(int index)
    {
        if (Index == index) return;
        var s = samples[index];
        video.Position = s.offset;
        var bytes = new byte[s.jpegBytes];
        for (int n=0; n<bytes.Length;)
        {
            int read = video.Read(bytes,n,bytes.Length-n);
            if (read == 0) throw new EndOfStreamException();
            n += read;
        }
        if (!Preview.LoadImage(bytes)) throw new InvalidDataException("Invalid JPEG");
        Index = index;
    }

    /// <summary>
    /// 再生と一時停止を切り替える。末尾から再開するときは先頭に戻る。
    /// <para>Toggles playback and rewinds when restarting at the end.</para>
    /// </summary>
    public void Toggle()
    {
        if (Playing) { Playing = false; return; }
        if (Index == Count-1) Seek(0);
        origin = Time.realtimeSinceStartupAsDouble - PlayheadMs/1000.0;
        Playing = true;
    }

    /// <summary>
    /// 実時間に対応する録画フレームまで進め、末尾で停止する。
    /// <para>Advances to the frame due at the current playback time and stops at the end.</para>
    /// </summary>
    public void Tick()
    {
        if (!Playing) return;
        double time = (Time.realtimeSinceStartupAsDouble - origin)*1000;
        int next = Index;
        while (next+1 < Count && samples[next+1].ms <= time) next++;
        Read(next);
        PlayheadMs=next==Count-1 ? Current.ms : time;
        if (next == Count-1) Playing = false;
    }

    /// <summary>
    /// 映像の読み込みを終了し、再生用テクスチャを解放する。
    /// <para>Closes the video stream and releases the replay texture.</para>
    /// </summary>
    public void Dispose()
    {
        video.Dispose();
        if (!Preview) return;
        if (Application.isPlaying) UnityEngine.Object.Destroy(Preview);
        else UnityEngine.Object.DestroyImmediate(Preview);
    }
}
