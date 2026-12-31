using System;
using System.Collections;
using System.IO;
using LibMotionCap;
using UnityEngine;

public sealed partial class PoseLab : MonoBehaviour
{
    static readonly int[] Edges = {
        0,1, 1,2, 2,3, 3,7, 0,4, 4,5, 5,6, 6,8, 9,10,
        11,12, 11,13, 13,15, 15,17, 15,19, 15,21, 17,19,
        12,14, 14,16, 16,18, 16,20, 16,22, 18,20,
        11,23, 12,24, 23,24, 23,25, 25,27, 27,29, 29,31, 27,31,
        24,26, 26,28, 28,30, 30,32, 28,32
    };
    static readonly Color Ink = new Color32(229,240,247,255), Dim = new Color32(146,171,191,255),
        Mint = new Color32(69,231,192,255), Gold = new Color32(255,179,87,255),
        Panel = new Color32(20,34,49,255), Grid = new Color32(39,59,78,255);
    readonly Vector2[] points = new Vector2[33];
    readonly float[] min = new float[4], max = new float[4];
    readonly string[] bones = { "L upper arm", "L forearm", "L thigh", "L shin" };
    readonly int[] ends = { 11,13, 13,15, 23,25, 25,27 };
    CameraFrames source;
    PoseSession inference;
    PoseTracker tracker => inference?.Active;
    InferenceSettings savedInference;
    InferenceSettings requestedInference => inference?.Requested ?? savedInference;
    PoseModelVariant liveModel => requestedInference.Model;
    bool modelPending => inference?.Pending != null;
    bool CanEditInference => CanConfigure && tracker!=null && source!=null && preview;

    [SerializeField] bool preprocessCamera;
    readonly PoseSample pending = new PoseSample { image=new Vector3[33], world=new Vector3[33], visibility=new float[33], presence=new float[33] };
    readonly PosePreprocessor filter = new PosePreprocessor { MinTorsoRatio=.15f, DetectHandOverlap=true };
    bool filtered;
    Texture2D preview;
    StandingPitch pitch = new StandingPitch();
    int index, rotation, frames;
    float lastFrame, interval, fps, lean;
    bool visible, measured, mirror = true, requesting;
    string device = "No device", status = "Starting";
    GUIStyle label;

    PoseRecording recording;
    readonly PoseLabPerformance performance = new PoseLabPerformance();
    double timedStart=-1;
    bool CountingDown => timedStart>=0 && recording==null;
    PoseReplay replay;
    bool compare;
    LimbComparison.Mode trial;
    static readonly int[] Rates = { 0,30,15,10,5 };
    int rate;
    int limb = 1;
    bool optics, perspective;
    float fov=50, elevation=10, appliedFov;
    readonly BodyComparison body = new BodyComparison();
    bool fullBody = true, assistedBody;
    HumanPreview mannequin;
    int avatarMode; // 0 skeleton, 1 Standard, 2 SD, 3 SuperSD
    RootMotionMode rootMode;
    void NextRootMode() => rootMode=rootMode==RootMotionMode.TorsoX ? RootMotionMode.InPlace : rootMode+1;

    // ライブと再生で同じ移動軸を選択。 / Share the root axes between live and replay.
    void RootButton(float x,float y,float width)
    {
        string hint=rootMode!=RootMotionMode.InPlace && mannequin?.RootReady!=true ? " / Stand still" : "";
        if(GUI.Button(new Rect(x,y,width,34),"Root: "+rootMode+hint))
            NextRootMode();
    }
    bool hideVideo;
    bool smoothAvatar=true,interpolateAvatar=true,plantFeet;
    enum LiveBlend { Fast, Soft, Off }
    LiveBlend liveBlend;
    bool AvatarView => compare && fullBody && avatarMode!=0;
    bool LiveAvatar => replay==null && avatarMode!=0;
    PoseFrame cameraSample;
    bool freshSample,liveLens,liveFeet=true;
    string AvatarLabel => "Avatar: "+HumanPreview.ModeName(avatarMode);
    void NextAvatar() => avatarMode=(avatarMode+1)%HumanPreview.ModeCount;

    // 再生状態の更新後にアバターを描画し、表示を抜けたらプレビューを解放する。
    // Updates the avatar after playback advances and releases the preview on exit.
    void LateUpdate()
    {
        if(!LiveAvatar && (!AvatarView || replay?.Comparison==null))
        {
            mannequin?.Dispose();
            mannequin=null;
            return;
        }
        try
        {
            if(mannequin==null || mannequin.Mode!=avatarMode)
            {
                mannequin?.Dispose();
                mannequin=null;
                mannequin=new HumanPreview(avatarMode);
            }
            mannequin.MotionMode=rootMode;
            if(LiveAvatar)
            {
                var camera=liveLens ? new PoseCamera(50,10) : default;
                double start=Time.realtimeSinceStartupAsDouble;
                mannequin.LiveCamera(freshSample ? cameraSample : null,start*1000,
                    camera,smoothAvatar,liveFeet,liveBlend!=LiveBlend.Off,liveBlend==LiveBlend.Fast);
                performance.AddAvatar(Time.realtimeSinceStartupAsDouble-start,mannequin.LastSolveSeconds);
                return;
            }
            body.Update(replay.Comparison,replay.Index,assistedBody,trial==LimbComparison.Mode.Rays);
            mannequin.Playback(body,replay.Comparison,replay.Index,replay.PlayheadMs,
                assistedBody,smoothAvatar,replay.Lookahead ? interpolateAvatar : liveBlend!=LiveBlend.Off,
                plantFeet,liveBlend==LiveBlend.Fast);
        }
        catch(Exception ex)
        {
            avatarMode=0;
            status="Avatar unavailable - see Console";
            Debug.LogException(ex);
        }
    }
    int layer; // 0 overlay, 1 raw, 2 fit
    Color FitColor => assistedBody ? Sky : Mint;
    static readonly Color Sky = new Color32(120,180,255,255);
    string[] sessions = Array.Empty<string>();
    int selected;
    string notice = "";
    PoseSample DisplaySample => compare ? replay.Cache.Current[replay.Index] : replay.Current;
    Vector3[] World => replay != null ? DisplaySample.world : filtered ? filter.World : tracker.WorldPoints;
    Vector3[] ImagePoints => replay != null ? DisplaySample.image : filtered ? filter.Image : tracker.ImagePoints;
    float[] Visibility => replay != null ? DisplaySample.visibility : filtered ? filter.Visibility : tracker.Visibility;
    float Reference => replay == null ? pitch.Degrees : replay.Current.referenceDeg;
    bool Calibrated => replay == null ? pitch.Ready : replay.Current.calibrated;

    // スマホ実機だけGPU優先。ライブラリとEditorはCPUが既定。
    // Prefer GPU on phones only. Library and Editor defaults stay on CPU.
    void Awake()
    {
        if (SupportsGpuTrial) savedInference.Backend=PoseBackend.GPU;
    }

    void OnEnable()
    {
        mobilePage=MobilePage.Views;
        wasMobile=false;
        pointerHeld=draggingTimeline=false;
        Refresh();
        StartCoroutine(Open(0));
    }

    // 保存済みの録画を探し、選択リストを更新する。
    // Scans saved sessions and refreshes the recording list.
    void Refresh()
    {
        selected = 0;
        try
        {
            sessions = Directory.Exists(PoseRecording.Root) ? Array.FindAll(
                Directory.GetDirectories(PoseRecording.Root), f =>
                    File.Exists(Path.Combine(f,"camera.mjpeg")) &&
                    new FileInfo(Path.Combine(f,"poses.jsonl")) is { Exists: true, Length: > 0 })
                : Array.Empty<string>();
            Array.Sort(sessions,StringComparer.Ordinal);
            Array.Reverse(sessions);
        }
        catch (Exception ex) { StorageError(ex); }
    }

    void StorageError(Exception ex)
    {
        Debug.LogException(ex);
        notice = "File error - see Console";
    }

    void StopRecording()
    {
        noticeUntil=Time.realtimeSinceStartupAsDouble+4;
        if(CountingDown) notice="Timer cancelled";
        timedStart=-1;
        if (recording == null) return;
        performance.Finish(Time.realtimeSinceStartupAsDouble);
        var session = recording;
        recording = null;
        try
        {
            session.Dispose();
            notice = session.Count > 0 ? $"Saved {session.Count} frames" : "No frames";
            Debug.Log($"PoseLab: {notice} in {session.Folder}");
            Refresh();
        }
        catch (Exception ex) { StorageError(ex); }
    }

    void OnApplicationPause(bool paused)
    {
        if (!paused) return;
        performance.Finish(Time.realtimeSinceStartupAsDouble);
        StopRecording();
    }

    // カメラ前に移動する時間を確保し、最初の保存フレームから30秒で停止する。
    // Allow time to step back, then record for 30 seconds from the first saved frame.
    void TickRecording(double now,bool hasFrame)
    {
        if(timedStart<0) return;
        if(recording!=null)
        {
            if(now-timedStart>=30) StopRecording();
            return;
        }
        if(now<timedStart || !hasFrame) return;
        try
        {
            recording=new PoseRecording();
            timedStart=now;
        }
        catch(Exception ex) { timedStart=-1; StorageError(ex); }
    }

    static string RecordingCue(double seconds)
    {
        if(seconds<0) return $"Starting in {Math.Ceiling(-seconds):0} s   /   Stand with arms down";
        string move=seconds<4 ? "Stand still, arms down" : seconds<10 ? "Shift weight, feet planted" :
            seconds<16 ? "Step sideways and back" : seconds<22 ? "Alternate knee lifts" :
            seconds<27 ? "Turn and face forward again" : "Stand still";
        return $"{Math.Ceiling(30-seconds):0} s left   /   {move}";
    }

    // 現在の録画フレームに映像、検出状態、傾きの表示を合わせる。
    // Synchronizes the video, detection state and pitch readout with the replay frame.
    void ShowReplay()
    {
        var sample = replay.Current;
        preview = replay.Preview;
        visible = DisplaySample.detected;
        measured = sample.pitchValid;
        lean = sample.pitchDeg;
        mirror = sample.mirror;
        status = visible ? "Replay" : "Replay / no pose";
        if (!compare) UpdateLengths();
    }

    // 読み込みが成功してからカメラを解放する。 / Keep the camera until the clip is ready.
    void OpenReplay(bool mobile)
    {
        var clip=new PoseReplay(sessions[selected]);
        if(mobile)
        {
            try
            {
                clip.Lookahead=false;
                clip.Standing=clip.UseMakeHuman=clip.Offscreen=true;
                clip.Reference=LimbComparison.Reference.Rest;
                clip.Camera=liveLens ? new PoseCamera(50,10) : default;
                clip.PrepareComparison(LimbComparison.Mode.Filtered,0);
            }
            catch { clip.Dispose(); throw; }
        }
        Release();
        replay=clip;
        optics=perspective=false;
        device=Path.GetFileName(sessions[selected]);
        if(mobile)
        {
            compare=fullBody=assistedBody=true;
            trial=LimbComparison.Mode.Filtered;
            plantFeet=liveFeet;
            rate=0;
            avatarMode=mobileAvatar;
            perspective=liveLens;
            appliedFov=50;
        }
        ShowReplay();
    }

    // 録画の開始・停止を両レイアウトで共有。 / Share capture actions across layouts.
    void ToggleRecording()
    {
        if(CountingDown || recording!=null) StopRecording();
        else { recording=new PoseRecording(); notice=""; }
    }

    void StartTimer()
    {
        timedStart=Time.realtimeSinceStartupAsDouble+5;
        notice="";
    }

    // 録画、再生、比較条件の変更を受け付ける。
    // Handles recording, playback and comparison controls.
    void Controls()
    {
        try
        {
            if (replay != null)
            {
                int previous = replay.Index;
                if (GUI.Button(new Rect(22,625,98,34),replay.Playing ? "Pause" : "Play")) replay.Toggle();
                if (GUI.Button(new Rect(128,625,54,34),"<")) replay.Seek(replay.Index-1);
                if (GUI.Button(new Rect(190,625,54,34),">")) replay.Seek(replay.Index+1);
                int target = Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(268,636,580,22),replay.Index,0,Math.Max(1,replay.Count-1)));
                if (target != replay.Index) replay.Seek(target);
                if (previous != replay.Index) ShowReplay();
                Text(866,628,$"#{replay.Index} / {replay.Count-1}    {replay.Current.ms/1000f:F2}s",Mint);
                if (GUI.Button(new Rect(22,668,160,32),"Back to camera")) StartCoroutine(Open(0));
                if (replay != null && GUI.Button(new Rect(196,668,170,32),compare ? "Original view" : "Compare IK"))
                {
                    if (!compare) replay.PrepareComparison(trial,Rates[rate]);
                    compare = !compare;
                    ShowReplay();
                }
                if (compare)
                {
                    GUI.backgroundColor = fullBody ? Mint : Color.white;
                    if (GUI.Button(new Rect(378,668,94,32),"Full Body")) fullBody=true;
                    for (int k=0;k<4;k++)
                    {
                        GUI.backgroundColor = !fullBody && k == limb ? Mint : Color.white;
                        if (GUI.Button(new Rect(478+k*93,668,88,32),LimbComparison.Names[k]))
                        {
                            fullBody=false;
                            limb=k;
                        }
                    }
                    GUI.backgroundColor = Color.white;
                    if (GUI.Button(new Rect(854,668,138,32),trial.ToString()))
                    {
                        trial=(LimbComparison.Mode)(((int)trial+1)%Enum.GetValues(typeof(LimbComparison.Mode)).Length);
                        replay.PrepareComparison(trial,Rates[rate]);
                    }
                    if (GUI.Button(new Rect(1000,668,100,32),rate==0 ? "All frames" : Rates[rate]+" fps"))
                    {
                        rate=(rate+1)%Rates.Length;
                        replay.PrepareComparison(trial,Rates[rate]);
                    }
                }
                return;
            }
            GUI.enabled = CountingDown || recording != null || (source != null && preview && !requesting && !modelPending);
            GUI.backgroundColor = recording != null ? Color.red : Color.white;
            if (GUI.Button(new Rect(22,625,160,34),CountingDown ? "Cancel timer" : recording == null ? "Record" : "Stop recording"))
            {
                ToggleRecording();
            }
            GUI.backgroundColor = Color.white;
            GUI.enabled = true;
            Text(196,629,recording == null ? notice :
                $"REC    {recording.Elapsed/1000f:F1}s    {recording.Count} frames",Gold,15,270);
            GUI.enabled = !requesting && !CountingDown && recording == null && sessions.Length > 0;
            if (GUI.Button(new Rect(480,625,70,34),"Older")) selected = (selected+1)%sessions.Length;
            Text(565,630,sessions.Length == 0 ? "No recordings" : Path.GetFileName(sessions[selected]),Ink);
            if (GUI.Button(new Rect(750,625,70,34),"Newer")) selected = (selected+sessions.Length-1)%sessions.Length;
            if (GUI.Button(new Rect(830,625,102,34),"Replay"))
            {
                OpenReplay(false);
            }
            GUI.enabled = true;
#if UNITY_EDITOR
            if (GUI.Button(new Rect(946,625,154,34),"Open folder"))
            {
                Directory.CreateDirectory(PoseRecording.Root);
                UnityEditor.EditorUtility.RevealInFinder(recording?.Folder ??
                    (sessions.Length > 0 ? sessions[selected] : PoseRecording.Root));
            }
#endif
            if(timedStart>=0)
                Text(22,665,RecordingCue(Time.realtimeSinceStartupAsDouble-timedStart),Mint,24,1076);
            else
            {
                Text(22,670,PoseRecording.Root,Dim,14,814);
                GUI.enabled=recording==null && source!=null && preview && !requesting && !modelPending;
                if(GUI.Button(new Rect(846,666,254,34),"Record 30 s   /   5 s delay"))
                {
                    StartTimer();
                }
            }
        }
        catch (Exception ex) { StorageError(ex); }
        finally { GUI.enabled = true; GUI.backgroundColor = Color.white; }
    }

    // カメラの使用許可と初期化を待ち、ライブ入力を準備する。
    // Prepares live capture after camera permission and initialization.
    IEnumerator Open(int step,bool preserveAvatar=false)
    {
        int previousAvatar=avatarMode;
        Release();
        if(preserveAvatar) avatarMode=previousAvatar;
        else if(MobileLayout) avatarMode=mobileAvatar;
        requesting = true;
#if UNITY_ANDROID && !UNITY_EDITOR
        var permission = UnityEngine.Android.Permission.Camera;
        if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(permission))
        {
            var callbacks = new UnityEngine.Android.PermissionCallbacks();
            bool done = false;
            callbacks.PermissionGranted += _ => done = true;
            callbacks.PermissionDenied += _ => done = true;
            UnityEngine.Android.Permission.RequestUserPermission(permission, callbacks);
            yield return new WaitUntil(() => done);
        }
        bool allowed = UnityEngine.Android.Permission.HasUserAuthorizedPermission(permission);
#else
        yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
        bool allowed = Application.HasUserAuthorization(UserAuthorization.WebCam);
#endif
        requesting = false;
        if (!allowed) { status = "Camera access denied"; yield break; }
        var devices = WebCamTexture.devices;
        if (devices.Length == 0) { status = "No camera found"; yield break; }
        index = (index + step + devices.Length) % devices.Length;
        device = devices[index].name;
        try
        {
            inference = new PoseSession(savedInference,allowCpuFallback:true);
            source = CameraFrames.Open(cameraRequest.ForDevice(device));
            interval = lastFrame = Time.realtimeSinceStartup;
            status = "Waiting for camera";
        }
        catch (Exception ex) { Fail(ex); }
    }

    // 切替結果の表示と計測はサンプル側で行う。
    // Keep UI notifications and timing in PoseLab.
    void ReportInferenceChange(double elapsed, bool changed)
    {
        if(inference.GpuError!=null)
            Debug.LogWarning($"PoseLab: GPU failed, retrying on CPU. {inference.GpuError}");
        if(inference.SwitchError!=null) Debug.LogException(inference.SwitchError);
        if(changed) ResetReference();
        RefreshCameraInfo();
        notice=inference.SwitchError!=null ? $"Switch failed, using {liveModel} {BackendLabel}" :
            inference.UsingFallback ? $"GPU failed, using {liveModel} CPU" :
            $"{liveModel} {BackendLabel} + first frame: {elapsed:0} ms";
        noticeUntil=Time.realtimeSinceStartupAsDouble+5;
        Debug.Log("PoseLab: "+notice);
    }

    // 直立補正、前処理、骨長の集計を新しい入力用に初期化する。
    // Resets pitch calibration, preprocessing and length statistics for fresh input.
    void ResetReference()
    {
        freshSample=false;
        mannequin?.ResetLive();
        filter.Reset();
        pending.detected=false;
        pitch = new StandingPitch();
        Array.Clear(max, 0, max.Length);
        Array.Fill(min, float.PositiveInfinity);
    }

    void Release()
    {
        performance.Finish(Time.realtimeSinceStartupAsDouble);
        settingsPanel=SettingsPanel.None;
        sensorWidth=sensorHeight=0;
        mannequin?.Dispose();
        mannequin=null;
        avatarMode=0;
        hideVideo=false;
        filter.Reset();
        filtered=false;
        pending.detected=false;
        StopRecording();
        replay?.Dispose();
        replay = null;
        compare = false;
        source?.Dispose();
        source = null;
        if(inference!=null)
        {
            savedInference=inference.Requested;
            inference.Dispose();
            inference=null;
        }
        preview = null;
        visible = measured = false;
        fps = frames = 0;
        ResetReference();
    }

    void OnDisable()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        ReleaseExport();
#endif
        StopAllCoroutines();
        Release();
    }

    void Fail(Exception ex)
    {
        Debug.LogException(ex);
        Release();
        status = ex.GetType().Name + " - see Console";
    }

    // 再生中は録画の時刻を進め、ライブ時は新しいカメラ画像を検出と記録に渡す。
    // Advances the replay clock or sends fresh camera frames to detection and recording.
    void Update()
    {
        freshSample=false;
        try
        {
            if(MobileLayout || wasMobile) UpdateMobileInput();
            if (replay != null)
            {
                int previous = replay.Index;
                replay.Tick();
                if (previous != replay.Index) ShowReplay();
                return;
            }
            if (source == null) return;
            double readStart=Time.realtimeSinceStartupAsDouble;
            float now = (float)readStart;
            if (!source.TryRead(out VideoFrame video))
            {
                TickRecording(Time.realtimeSinceStartupAsDouble,false);
                if (now - lastFrame > 2)
                {
                    performance.Finish(readStart);
                    inference.CancelPending();
                    if(timedStart>=0) StopRecording();
                    if(visible) mannequin?.ResetLive();
                    visible = measured = false;
                    fps = frames = 0;
                    interval = now;
                    status = "No frames - retry camera";
                }
                return;
            }
            var frame=video.Texture;
            long ms=video.TimestampMs;
            double readSeconds=Time.realtimeSinceStartupAsDouble-readStart;
            lastFrame = now;
            TickRecording(ms*.001,true);
            preview = frame;
            UpdateCameraInfo(readStart);
            var previousTracker=tracker;
            bool switching=modelPending || previousTracker==null;
            double detectStart=Time.realtimeSinceStartupAsDouble;
            visible=inference.Detect(video);
            double inferenceSeconds=Time.realtimeSinceStartupAsDouble-detectStart;
            switching |= previousTracker!=tracker;
            if(switching)
            {
                performance.Finish(readStart);
                ReportInferenceChange(inferenceSeconds*1000,previousTracker!=tracker);
                // 初期化時間と切替前の入力を新しい FPS に含めない。
                // Exclude setup time and samples from the previous model.
                now=lastFrame=interval=Time.realtimeSinceStartup;
                frames=0;
                fps=0;
            }
            else
            {
                performance.BeginFrame(readStart,liveModel,recording!=null,avatarMode);
                frames++;
            }
            if (now - interval >= 1)
            {
                fps = frames / (now - interval);
                interval = now;
                frames = 0;
            }
            status = visible ? "Tracking" : "Looking for a person";
            double diagnosticStart=Time.realtimeSinceStartupAsDouble;
            if (preprocessCamera && visible) FilterCamera(PreviewWidth,PreviewHeight,ms);
            else if (pending.detected)
            {
                filtered = pending.detected = false;
                filter.Reset();
            }
            measured = visible && StandingPitch.TryMeasure(tracker.WorldPoints, tracker.Reliability, out lean);
            if (measured) pitch.Sample(lean, ms);
            else pitch.RestartWindow();
            double diagnosticSeconds=Time.realtimeSinceStartupAsDouble-diagnosticStart;
            try
            {
                recording?.Append(frame,ms,rotation,mirror,tracker,visible,pitch,measured,lean,
                    RemainingRotation,performance.CameraInfo);
                if(!switching) performance.AddInput(source,readSeconds,inferenceSeconds,diagnosticSeconds,recording);
            }
            catch (Exception ex) { StopRecording(); StorageError(ex); }
            // 生の録画と診断表示から独立した、先読みなしのアバター入力。
            // Use raw tracking for the live rig, independent of the diagnostic overlay.
            if(LiveAvatar)
            {
                cameraSample=inference.LastFrame;
                freshSample=true;
            }
            UpdateLengths();
        }
        catch (Exception ex) { Fail(ex); }
    }

    // Only the diagnostic skeleton lags the camera. Preserve raw recording and pitch.
    // 診断用の骨格だけを1入力遅らせて急変を確認する。録画と直立計測は元の入力を使う。
    // Delays only the diagnostic skeleton by one sample to check jumps. Recording and pitch use raw input.
    void FilterCamera(int width,int height,long ms)
    {
        filtered = pending.detected && pending.width==width && pending.height==height &&
            ms>pending.ms && ms-pending.ms<=230;
        if (filtered)
        {
            var q = filter.Process(pending.image,pending.world,pending.visibility,width,height,pending.ms,
                tracker.ImagePoints,tracker.WorldPoints,ms,pending.presence);
            status = "Filtered -1  " + QualityLabel(q);
        }
        else filter.Reset();
        Array.Copy(tracker.ImagePoints,pending.image,33);
        Array.Copy(tracker.WorldPoints,pending.world,33);
        Array.Copy(tracker.Visibility,pending.visibility,33);
        Array.Copy(tracker.Presence,pending.presence,33);
        pending.width=width;
        pending.height=height;
        pending.ms=ms;
        pending.detected=true;
    }

    // 検出できた骨の長さについて観測範囲を更新する。
    // Updates the observed length range of each detected segment.
    void UpdateLengths()
    {
        if (!visible) return;
        for (int i = 0; i < bones.Length; i++)
        {
            float length = Length(i);
            if (length <= 0) continue;
            min[i] = Mathf.Min(min[i], length);
            max[i] = Mathf.Max(max[i], length);
        }
    }

    float Length(int i)
    {
        int a = ends[i*2], b = ends[i*2+1];
        float Score(int j) => replay==null ? (filtered ? filter.Reliability[j] : tracker.Reliability[j]) :
            LandmarkReliability.Observation(ImagePoints[j],Visibility[j],DisplaySample.presence?[j] ?? -1);
        return Score(a) < .65f || Score(b) < .65f ? 0 :
            Vector3.Distance(World[a], World[b]) * 100;
    }

    static void Box(Rect r, Color color)
    {
        GUI.color = color;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = Color.white;
    }

    void Text(float x, float y, string text, Color color, int size = 15, float width = 1060)
    {
        label.fontSize = size;
        label.normal.textColor = color;
        GUI.Label(new Rect(x,y,width,size+10), text, label);
    }

    static void Line(Vector2 a, Vector2 b, Color color, float thickness)
    {
        Vector2 delta = b - a;
        var saved = GUI.matrix;
        GUI.matrix = saved * Matrix4x4.TRS(a, Quaternion.Euler(0,0,Mathf.Atan2(delta.y, delta.x)*Mathf.Rad2Deg), Vector3.one);
        Box(new Rect(0,-thickness/2,delta.magnitude,thickness),color);
        GUI.matrix = saved;
    }

    void Skeleton(Rect area, bool image, bool side, bool corrected)
    {
        if (!visible) return;
        var world = World;
        var hip = (world[23]+world[24])*.5f;
        var q = corrected ? Quaternion.AngleAxis(Reference,Vector3.right) : Quaternion.identity;
        for (int i=0; i<33; i++)
        {
            var p = image ? ImagePoints[i] : q * (world[i] - hip);
            if (image)
                points[i] = area.position + new Vector2((mirror ? 1-p.x : p.x)*area.width,p.y*area.height);
            else
                points[i] = area.center + new Vector2(side ? -p.z : mirror ? -p.x : p.x,-p.y)*area.height*.44f;
        }
        Color color = corrected || image ? Mint : Gold;
        for (int i=0; i<Edges.Length; i+=2)
        {
            int a = Edges[i], b = Edges[i+1];
            if (!area.Contains(points[a]) || !area.Contains(points[b])) continue;
            var tint = color;
            if (Mathf.Min(Visibility[a],Visibility[b]) < .5f) tint.a = .28f;
            Line(points[a],points[b],tint,corrected || image ? 3 : 2);
        }
        var neck = (points[11]+points[12])*.5f;
        var head = (points[7]+points[8])*.5f;
        if (area.Contains(head) && area.Contains(neck)) Line(neck,head,color,2);
        for (int i=0; i<33; i++)
            if (area.Contains(points[i]) && Visibility[i] >= .5f)
                Box(new Rect(points[i].x-2,points[i].y-2,4,4),color);
    }

    // 生の骨格と推定した全身の姿勢を重ねて描く。
    // Overlays the raw skeleton and the fitted full-body pose.
    void DrawBody(Rect area, bool image, bool side)
    {
        if (!body.Detected) return;
        for (int pass=0;pass<2;pass++)
        {
            bool fit=pass==1;
            if ((fit && layer==1) || (!fit && layer==2)) continue;
            var color=fit ? FitColor : Gold;
            float width=!fit && layer==0 ? 5 : 2.5f;
            for (int i=0;i<=28;i++)
            {
                if (image)
                {
                    var p=body.OnImage(i,fit);
                    points[i]=area.position+new Vector2((mirror ? 1-p.x : p.x)*area.width,p.y*area.height);
                }
                else
                {
                    var p=body.OnView(i,fit);
                    points[i]=area.center+new Vector2(side ? -p.z : mirror ? -p.x : p.x,-p.y)*(area.height/body.Scale);
                }
            }
            void Segment(Vector2 a,Vector2 b,float confidence)
            {
                if (!area.Contains(a) || !area.Contains(b)) return;
                var tint=color;
                if (confidence<.5f) tint.a=.38f;
                Line(a,b,tint,width);
                float d=width+2;
                Box(new Rect(b.x-d/2,b.y-d/2,d,d),tint);
            }
            void Bone(int a,int b) => Segment(points[a],points[b],Mathf.Min(body.Visibility[a],body.Visibility[b]));
            // Keep the raw shoulder-to-hip connections even when just one
            // half of the body was relabelled. The fit then shows the repair.
            bool showTilt=side && replay.Comparison[replay.Index,0].ready;
            if (!fit || layer==2 || body.TorsoSwapped || showTilt)
            {
                bool crossed=!fit && body.TorsoSwapped;
                Bone(11,crossed ? 24 : 23);
                Bone(12,crossed ? 23 : 24);
            }
            if (!fit || layer==2 || showTilt)
            {
                Bone(11,12); Bone(24,23);
                var head=(points[7]+points[8])*.5f;
                Segment((points[11]+points[12])*.5f,head,body.Visibility[0]);
                Bone(7,0); Bone(0,8); Bone(8,7);
            }
            for (int k=0;k<4;k++)
            {
                if (fit && !body.Valid[k]) continue;
                int root=LimbComparison.Root(k);
                Bone(root,root+2);
                Bone(root+2,root+4);
            }
        }
    }

    // 正面または側面のパネルに、選択中の骨格やアバターを描く。
    // Draws the selected skeleton or avatar in a front or side panel.
    void View(int x, bool side)
    {
        var r = new Rect(x,110,282,346);
        if(AvatarView || LiveAvatar)
        {
            if(hideVideo) r=new Rect(side ? 568 : 22,110,532,346);
            Box(r,Panel);
            if(mannequin!=null && mannequin.Visible && mannequin.Mode==avatarMode)
            {
                var target=new Rect(0,0,282,346);
                target.center=r.center;
                bool flip=mirror && !side;
                GUI.DrawTextureWithTexCoords(target,mannequin.View(side),new Rect(flip ? 1 : 0,0,flip ? -1 : 1,1));
            }
            else Text(r.x+12,266,"Waiting for full pose",Dim,15,250);
            return;
        }
        Box(r,Panel);
        for (int i = -4; i<=4; i++)
        {
            float d = i*r.height*.11f;
            Box(new Rect(x,r.center.y+d,r.width,1),Grid);
            if (Mathf.Abs(i)<4) Box(new Rect(r.center.x+d,r.y,1,r.height),i==0 ? Dim : Grid);
        }
        if (compare)
        {
            if (fullBody)
            {
                DrawBody(r,false,side);
                return;
            }
            var e = replay.Comparison[replay.Index,limb];
            if (!e.Valid) return;
            // Align the shoulder/hip at the origin so the two fits share a scale.
            float scale = 125f/(e.xy.upper.magnitude+e.xy.lower.magnitude);
            Vector2 Project(Vector3 v) => r.center + new Vector2(side ? -v.z : mirror ? -v.x : v.x, -v.y)*scale;
            void Draw(LimbSolver.Result pose,Color tint,float width)
            {
                var joint = Project(pose.upper);
                var tip = Project(pose.Tip);
                Line(r.center,joint,tint,width);
                Line(joint,tip,tint,width);
                float d = width+5;
                Box(new Rect(joint.x-d/2,joint.y-d/2,d,d),tint);
                Box(new Rect(tip.x-d/2,tip.y-d/2,d,d),tint);
            }
            Draw(e.xy,Mint,7);
            Draw(e.assisted,Sky,3);
            Box(new Rect(r.center.x-4,r.center.y-4,8,8),Ink);
            return;
        }
        Skeleton(r,false,side,false);
        if (Calibrated) Skeleton(r,false,side,true);
    }

    static string QualityLabel(PoseQuality q)
    {
        string text = q.SmallTorso ? "Small torso  " : "";
        if (q.TrackBreak) text += "Reset  ";
        if (q.Edge!=0) text += "Edge  ";
        if (q.Overlap!=0) text += "Overlap  ";
        for (int i=13;i<=28;i++)
            if ((q.Jumps & (1u<<i))!=0)
                text += i + ((q.Corrected & (1u<<i))!=0 ? "* " : "? ");
        return text.Length==0 ? "OK" : text;
    }

    // 映像、比較ビュー、診断値、操作パネルを画面に配置する。
    // Lays out video, comparison views, diagnostics and controls.
    void OnGUI()
    {
        if(MobileLayout)
        {
            if(Event.current.type==EventType.Repaint) DrawMobile();
            return;
        }
        label ??= new GUIStyle(GUI.skin.label) { clipping = TextClipping.Clip, wordWrap = false };
        var saved = GUI.matrix;
        float s = Mathf.Min(Screen.width/1120f,Screen.height/710f);
        GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width-1120*s)/2,(Screen.height-710*s)/2),Quaternion.identity,Vector3.one*s);
        if(settingsPanel!=SettingsPanel.None)
        {
            DrawLiveSettings(false);
            GUI.matrix=saved;
            return;
        }
        Text(22,10,"POSE LAB",Ink,26);
        if(!AvatarView) Text(196,18,status,visible ? Mint : Gold,16,compare ? 165 : 340);
        if(compare)
        {
            GUI.backgroundColor=replay.Lookahead ? Color.white : Mint;
            if(GUI.Button(new Rect(AvatarView ? 724 : 370,10,164,32),replay.Lookahead ? "Lookahead ON" : "Lookahead OFF"))
            {
                replay.Lookahead=!replay.Lookahead;
                replay.PrepareComparison(trial,Rates[rate]);
            }
            GUI.backgroundColor=Color.white;
        }
        if(AvatarView)
        {
            bool active=replay.Lookahead ? interpolateAvatar : liveBlend!=LiveBlend.Off;
            GUI.backgroundColor=active ? Mint : Color.white;
            string action=replay.Lookahead ? (interpolateAvatar ? "Interp ON" : "Interp OFF") : "Blend: "+liveBlend;
            if(GUI.Button(new Rect(196,10,152,32),action))
            {
                if(replay.Lookahead) interpolateAvatar=!interpolateAvatar;
                else liveBlend=(LiveBlend)(((int)liveBlend+1)%3);
            }
            GUI.backgroundColor=smoothAvatar ? Mint : Color.white;
            if(GUI.Button(new Rect(360,10,166,32),smoothAvatar ? "Smooth ON" : "Smooth OFF"))
                smoothAvatar=!smoothAvatar;
            GUI.backgroundColor=Color.white;
        }
        if(AvatarView)
        {
            GUI.backgroundColor=plantFeet ? Mint : Color.white;
            if(GUI.Button(new Rect(538,10,174,32),plantFeet ? "Foot Lock ON" : "Foot Lock OFF"))
                plantFeet=!plantFeet;
            GUI.backgroundColor=Color.white;
        }
        else Text(556,18,replay!=null ? replay.SourceLabel : $"{liveModel} {BackendLabel}  {fps:0.0} fps",Ink,16);
        bool whole=compare && fullBody;
        if (compare)
        {
            if (trial==LimbComparison.Mode.Filtered &&
                GUI.Button(new Rect(22,41,215,25),replay.DetectHandOverlap ? "Hand overlap ON" : "Hand overlap OFF"))
            {
                replay.DetectHandOverlap=!replay.DetectHandOverlap;
                replay.PrepareComparison(trial,Rates[rate]);
            }
            var sample=replay.Comparison.Sample(replay.Index);
            if (sample.detected)
                for (int k=0;k<2;k++)
                {
                    var e=replay.Comparison[replay.Index,k];
                    int index=15+(k^(e.swaps&1));
                    float raw=sample.visibility[index];
                    string held=e.held ? "   HOLD" : "";
                    float presence=sample.presence?[index] ?? -1;
                    string V(float x) => x<0 ? "—" : x.ToString("F2");
                    Text(256+422*k,41,$"{(k==0 ? "L" : "R")} wrist    Vis {V(raw)}    Pres {V(presence)}    Reliability {e.wristTrust:F2}{held}",e.wristTrust<.5f ? Gold : Dim,14,419);
                }
        }
        if (whole)
        {
            body.Update(replay.Comparison,replay.Index,assistedBody,trial==LimbComparison.Mode.Rays);
            if(!AvatarView) Text(770,18,"RAW",layer==2 ? Dim : Gold,16);
            Text(AvatarView ? 900 : 850,18,AvatarView ? (assistedBody ? "XY + Z" : "XY") :
                assistedBody ? "IK   /   XY + Z" : "IK   /   XY",!AvatarView && layer==1 ? Dim : FitColor,16);
            if(GUI.Button(new Rect(975,10,125,32),AvatarLabel))
                NextAvatar();
        }
        else if(replay==null)
        {
            GUI.enabled=CanEditInference;
            if(GUI.Button(new Rect(556,41,162,26),modelPending ? "Switching..." : "Inference settings")) EditInference();
            GUI.enabled=true;
            Text(764,18,LiveAvatar ? "LIVE   /   XY + Z" : filtered ? "FILTER" : "RAW",LiveAvatar ? Sky : Gold,16,180);
            GUI.enabled=source!=null;
            if(GUI.Button(new Rect(938,10,162,32),AvatarLabel)) NextAvatar();
            GUI.enabled=true;
            Text(764,47,LiveAvatar ? "Filtered   /   MakeHuman   /   Stance" :
                Calibrated ? $"CORRECTED    {Reference:+0.0;-0.0;0.0}° ref" : "NO REFERENCE",Dim,14,336);
        }
        else
        {
            Text(770,18,compare ? "XY only" : replay==null && filtered ? "FILTER" : "RAW",compare ? Mint : Gold,16);
            Text(860,18,compare ? "XY + depth hint" : Calibrated ? $"CORRECTED    {Reference:+0.0;-0.0;0.0}° ref" : "NO REFERENCE",compare ? Sky : Calibrated ? Mint : Dim,16);
        }
        if(AvatarView)
        {
            if(GUI.Button(new Rect(22,68,118,32),hideVideo ? "Show video" : "Hide video")) hideVideo=!hideVideo;
            Text(148,73,$"Pose #{replay.Comparison.SourceFrame(replay.Index)}",Ink,16,130);
        }
        else Text(22,73,whole ? $"VIDEO   /   pose #{replay.Comparison.SourceFrame(replay.Index)}" : device,Ink,16,compare ? 256 : replay==null ? 310 : 480);
        if(replay==null)
        {
            GUI.enabled=CanConfigure;
            if(GUI.Button(new Rect(340,68,164,32),"Camera settings")) EditCamera();
            GUI.enabled=true;
        }
        if (compare)
        {
            GUI.backgroundColor=replay.UseMakeHuman ? Mint : Color.white;
            if (GUI.Button(new Rect(282,68,222,32),replay.UseMakeHuman ? "Bones: MakeHuman" : "Bones: Estimated"))
            {
                replay.UseMakeHuman=!replay.UseMakeHuman;
                replay.PrepareComparison(trial,Rates[rate]);
            }
            GUI.backgroundColor=Color.white;
        }
        if (whole)
        {
            if(!AvatarView || !hideVideo) Text(520,73,"FRONT",Ink,16);
            GUI.backgroundColor=replay.Reference==LimbComparison.Reference.Off ? Color.white : Mint;
            if (GUI.Button(new Rect(592,68,210,32),"Neutral: "+replay.Reference))
            {
                replay.Reference=(LimbComparison.Reference)(((int)replay.Reference+1)%3);
                replay.PrepareComparison(trial,Rates[rate]);
            }
            GUI.backgroundColor=Color.white;
        }
        else Text(520,73,LiveAvatar ? "FRONT   /   live" : compare ? "FRONT   /   "+LimbComparison.Names[limb] : "FRONT   /   world",Ink,16);
        if(whole)
        {
            string lens=perspective ? $"{appliedFov:0}/{replay.Camera.Elevation:+0;-0;0}" : trial==LimbComparison.Mode.Rays ? "Rays" : "Ortho";
            if(GUI.Button(new Rect(818,68,282,32),$"SIDE   /   {lens}   /   Edge {(replay.Offscreen ? "ON":"OFF")}")) optics=!optics;
        }
        else Text(818,73,"SIDE   /   toward camera  →",Ink,16);
        var feed = new Rect(22,110,482,346);
        Box(feed,Panel);
        if (preview && !(AvatarView && hideVideo))
        {
            float fit = Mathf.Min(feed.width/PreviewWidth,feed.height/PreviewHeight);
            feed.size = new Vector2(PreviewWidth,PreviewHeight)*fit;
            feed.center = new Vector2(263,283);
            DrawCameraImage(feed);
            if (whole) DrawBody(feed,true,false);
            else Skeleton(feed,true,false,false);
            if (compare && !whole && trial==LimbComparison.Mode.Filtered)
            {
                for (int k=0;k<4;k++)
                {
                    var e=replay.Comparison[replay.Index,k];
                    for (int offset=2;offset<=4;offset+=2)
                    {
                        if ((e.quality.Corrected & (1u<<(LimbComparison.Root(k)+offset)))==0) continue;
                        var p=offset==2 ? e.middle : e.tip;
                        var at=feed.position+new Vector2((mirror ? 1-p.x : p.x)*feed.width,p.y*feed.height);
                        if (feed.Contains(at)) Box(new Rect(at.x-4,at.y-4,8,8),Gold);
                    }
                }
            }
        }
        View(520,false);
        View(818,true);
        if(AvatarView && hideVideo)
        {
            Text(38,122,"FRONT",Ink,16,100);
            Text(584,122,"SIDE",Ink,16,100);
        }
        if (whole && replay.Reference!=LimbComparison.Reference.Off)
        {
            var q=replay.Comparison[replay.Index,0];
            Text(826,114,q.ready ? $"Neutral pitch   {q.pitch:+0.0;-0.0;0.0}°" : "Waiting for arms down",q.ready ? Mint : Gold,14,264);
        }
        if (!compare)
        {
            GUI.enabled = !requesting && !CountingDown && recording == null && replay == null;
            if (GUI.Button(new Rect(22,472,145,36),"Retry camera")) StartCoroutine(Open(0));
            if (GUI.Button(new Rect(177,472,157,36),"Next camera")) StartCoroutine(Open(1));
            GUI.enabled = replay == null;
            if (GUI.Button(new Rect(344,472,160,36),mirror ? "Mirror ON" : "Mirror OFF")) mirror = !mirror;
            GUI.enabled = source != null && !LiveAvatar;
            if (GUI.Button(new Rect(520,472,192,36),"Set upright / 1.5 s")) pitch.Begin();
            GUI.enabled = source != null;
            if (GUI.Button(new Rect(722,472,80,36),"Reset")) ResetReference();
            GUI.enabled = true;
            if(LiveAvatar) Text(818,478,mannequin?.NeutralReady==true ? "Neutral: Ready" : "Neutral: Stand with arms down",Mint,15,280);
            else Text(818,474,measured ? $"Pitch   {lean:0.0}°" + (Calibrated ? $"   →   {lean-Reference:0.0}°" : "") : "Pitch   —",Ink,18);
        }
        if (compare)
        {
            GUI.enabled = replay.Cache.Available;
            if (GUI.Button(new Rect(22,472,180,36),"Source: "+replay.SourceLabel))
            {
                try
                {
                    replay.Cache.Next();
                    replay.PrepareComparison(trial,Rates[rate]);
                    ShowReplay();
                }
                catch (Exception ex) { StorageError(ex); status = notice; }
            }
            GUI.enabled = true;
            if (GUI.Button(new Rect(214,472,130,36),"Split baseline"))
            {
                trial=LimbComparison.Mode.Split;
                replay.PrepareComparison(trial,Rates[rate]);
            }
            if (GUI.Button(new Rect(354,472,130,36),"Balance"))
            {
                trial=LimbComparison.Mode.Balance;
                replay.PrepareComparison(trial,Rates[rate]);
            }
            if (GUI.Button(new Rect(494,472,130,36),"Kinetic"))
            {
                trial=LimbComparison.Mode.Kinetic;
                replay.PrepareComparison(trial,Rates[rate]);
            }
            if (GUI.Button(new Rect(634,472,118,36),"Filtered"))
            {
                trial=LimbComparison.Mode.Filtered;
                replay.PrepareComparison(trial,Rates[rate]);
            }
            var e = replay.Comparison[replay.Index,limb];
            string swap = !replay.CorrectSides ? "OFF" : e.swaps == 0 ? "ON" : e.swaps == 1 ? "Upper" : e.swaps == 2 ? "Lower" : "Both";
            GUI.backgroundColor=!replay.CorrectSides ? Color.white : e.swaps==0 ? Mint : Gold;
            if(GUI.Button(new Rect(762,472,103,36),"L/R: "+swap))
            {
                replay.CorrectSides=!replay.CorrectSides;
                replay.PrepareComparison(trial,Rates[rate]);
            }
            GUI.backgroundColor=Color.white;
            if (trial==LimbComparison.Mode.Filtered && e.quality.TorsoHeightRatio>0)
                Text(870,476,QualityLabel(e.quality),Gold,14,235);
            if(whole && optics)
            {
                bool update=false;
                if(GUI.Button(new Rect(22,524,182,34),perspective ? "Perspective ON" : "Perspective OFF"))
                {
                    perspective=!perspective;
                    update=true;
                }
                if(GUI.Button(new Rect(216,524,188,34),replay.Offscreen ? "Offscreen ON" : "Offscreen OFF"))
                {
                    replay.Offscreen=!replay.Offscreen;
                    update=true;
                }
                if(GUI.Button(new Rect(926,524,170,34),"Done"))
                {
                    if(perspective) { fov=appliedFov; elevation=replay.Camera.Elevation; }
                    optics=false;
                }
                Text(22,571,$"Vertical FOV {fov:0}",Ink,16,160);
                fov=Mathf.Round(GUI.HorizontalSlider(new Rect(186,580,218,20),fov,30,90));
                Text(430,571,$"Elevation {elevation:+0;-0;0}",Ink,16,160);
                elevation=Mathf.Round(GUI.HorizontalSlider(new Rect(594,580,218,20),elevation,-30,30));
                bool applyLens=GUI.Button(new Rect(926,570,170,34),"Apply lens");
                if(applyLens)
                {
                    perspective=true;
                    update=true;
                }
                if(update)
                {
                    if(perspective!= (replay.Camera.InverseFocal>0) || applyLens)
                    {
                        appliedFov=fov;
                        replay.Camera=perspective ? new PoseCamera(fov,elevation) : default;
                    }
                    replay.PrepareComparison(trial,Rates[rate]);
                }
            }
            else if (whole)
            {
                if(AvatarView && hideVideo)
                {
                    Text(22,528,"Left",Mint,16,70);
                    Text(100,528,"Right",Gold,16,70);
                    Text(180,528,"Fixed proportions",Dim,15,180);
                }
                else for (int i=0;i<3;i++)
                {
                    GUI.backgroundColor = layer==i ? (i==1 ? Gold : FitColor) : Color.white;
                    if (GUI.Button(new Rect(22+i*108,524,102,34),i==0 ? "Overlay" : i==1 ? "Raw only" : "IK only")) layer=i;
                }
                GUI.backgroundColor=assistedBody ? Color.white : Mint;
                if (GUI.Button(new Rect(380,524,105,34),"XY")) assistedBody=false;
                GUI.backgroundColor=assistedBody ? Sky : Color.white;
                if (GUI.Button(new Rect(491,524,105,34),"XY + Z")) assistedBody=true;
                GUI.backgroundColor=Color.white;
                GUI.backgroundColor=replay.Standing ? Mint : Color.white;
                if (GUI.Button(new Rect(618,524,136,34),replay.Standing ? "Stance ON" : "Stance OFF"))
                {
                    replay.Standing=!replay.Standing;
                    replay.PrepareComparison(trial,Rates[rate]);
                }
                GUI.backgroundColor=Color.white;
                float support=Mathf.Max(replay.Comparison[replay.Index,2].StanceFor(assistedBody),
                                        replay.Comparison[replay.Index,3].StanceFor(assistedBody));
                string stance=replay.Standing ? $"   /   stance {support:P0}" : "";
                if(AvatarView) RootButton(768,524,332);
                else Text(768,528,!body.Detected ? "No pose" : $"{trial}   /   {body.Count} of 4{stance}",body.Count==4 ? Ink : Gold,15,330);
                for (int k=0;k<4;k++)
                {
                    var joint=replay.Comparison[replay.Index,k];
                    float angle=assistedBody ? joint.assisted.Angle : joint.xy.Angle;
                    string rawAngle=body.Detected ? $"{body.RawAngles[k]:F0}°" : "—";
                    string fitAngle=joint.Valid ? $"{angle:F0}°" : "—";
                    Text(22+k*270,575,LimbComparison.Names[k]+(joint.outside ? "*" : ""),Dim,16);
                    if(AvatarView)
                    {
                        Text(114+k*270,575,"IK "+fitAngle,FitColor,14,72);
                        string output=mannequin?.Visible==true ? $"{mannequin.JointAngle(k):F0}°" : "—";
                        Text(188+k*270,575,"Rig "+output,Ink,14,80);
                    }
                    else
                    {
                        if (layer!=2) Text(118+k*270,575,rawAngle,Gold,17);
                        if (layer!=1) Text(180+k*270,575,fitAngle,FitColor,17);
                    }
                }
            }
            else
            {
                Text(22,520,trial==LimbComparison.Mode.Filtered
                    ? (replay.Lookahead ? "Gold: interpolated point   /   ? suspect   * corrected   /   IK uses one sample of lookahead" :
                        "No lookahead   /   ? suspect   /   isolated jumps are reported without future confirmation")
                    : "Fixed-length fit   /   shoulder or hip at center   /   straight = 180°   /   reach = end-to-end distance ÷ total length",Dim);
                if (e.Valid)
                {
                    float total = e.xy.upper.magnitude + e.xy.lower.magnitude;
                    Text(22,563,$"Sampled   {e.raw:F1}°",Gold,19);
                    Text(300,563,$"XY   {e.xy.Angle:F1}°     reach {e.xy.Tip.magnitude/total:P0}",Mint,19);
                    Text(680,563,$"XY + Z   {e.assisted.Angle:F1}°     reach {e.assisted.Tip.magnitude/total:P0}",Sky,19);
                    Text(22,592,"Depth / total length",Dim);
                    Text(300,592,DepthLabel(e.xy,total),Mint);
                    Text(680,592,DepthLabel(e.assisted,total),Sky);
                }
                else Text(22,563,"Insufficient observations",Dim,19);
            }
        }
        else if(LiveAvatar)
        {
            if(GUI.Button(new Rect(22,530,162,36),"Blend: "+liveBlend))
                liveBlend=(LiveBlend)(((int)liveBlend+1)%3);
            if(GUI.Button(new Rect(196,530,166,36),smoothAvatar ? "Smooth ON" : "Smooth OFF"))
                smoothAvatar=!smoothAvatar;
            if(GUI.Button(new Rect(374,530,174,36),liveFeet ? "Foot Lock ON" : "Foot Lock OFF"))
                liveFeet=!liveFeet;
            if(GUI.Button(new Rect(560,530,225,36),liveLens ? "Lens: 50° / +10°" : "Lens: Ortho"))
            {
                liveLens=!liveLens;
                mannequin?.ResetLive();
            }
            RootButton(797,530,303);
            Text(22,581,$"Live   /   {liveModel}   /   No lookahead     ·     Record saves the camera video and raw landmarks.",Dim,16,1080);
        }
        else
        {
            Text(22,520,pitch.Measuring ? $"Stand still facing camera. Keep shoulders and hips visible.    {pitch.Progress:P0}" :
                "Stand upright, then press Set upright.    /    Left limb length in cm    ·    current  [min – max]",Dim);
            for (int i=0; i<4; i++)
            {
                float x = 22+272*i;
                float len = visible ? Length(i) : 0;
                Text(x,560,bones[i],Dim);
                Text(x,585,(len > 0 ? $"{len:0.0}" : "—") + (max[i]>0 ? $"    [{min[i]:0.0} – {max[i]:0.0}]" : ""),Ink,19);
            }
        }
        Controls();
        GUI.matrix = saved;
    }

    static string DepthLabel(LimbSolver.Result pose, float total)
    {
        float z = pose.Tip.z / total;
        if (Mathf.Abs(z)<.01f) return "Level with root";
        return $"{Mathf.Abs(z):P0}  {(z < 0 ? "toward camera" : "away from camera")}";
    }
}
