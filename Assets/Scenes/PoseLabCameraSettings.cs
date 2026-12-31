using UnityEngine;
using LibMotionCap;

public sealed partial class PoseLab
{
    static readonly Vector2Int[] CameraSizes = {
        new Vector2Int(640,480), new Vector2Int(480,640), new Vector2Int(320,240),
        new Vector2Int(240,320), new Vector2Int(1280,720), Vector2Int.zero
    };
    static readonly int[] CameraRates = {30,15,60,0};

    // Apply までカメラを止めず、要求値と実測値を区別する。
    // Stage changes until Apply. Device output can differ from the request.
    struct CameraRequest
    {
        public int size, rate;
        public bool points;
        public Vector2Int Size => CameraSizes[size];
        public int Fps => CameraRates[rate];
        public string Dimensions => Size.x==0 ? "Auto" : $"{Size.x}x{Size.y}";
        public string Rate => Fps==0 ? "Auto" : Fps.ToString();
        public string Method => points ? "Points" : "Pixels";
        public CameraSettings ForDevice(string name) => new CameraSettings {
            DeviceName=name, Width=Size.x, Height=Size.y, Fps=Fps,
            Rotation=points ? CameraRotationMode.Points : CameraRotationMode.Pixels
        };
    }

    CameraRequest cameraRequest, draft;
    static bool SupportsGpuTrial => Application.platform==RuntimePlatform.Android ||
        Application.platform==RuntimePlatform.IPhonePlayer;
    string BackendLabel => tracker==null ? "—" : tracker.Backend==PoseBackend.GPU ? "GPU" : "CPU";
    enum SettingsPanel { None, Camera, Inference }
    SettingsPanel settingsPanel;
    InferenceSettings draftInference;
    bool draftMirror, sensorFlip;
    int sensorWidth, sensorHeight;
    bool CanConfigure => replay==null && !requesting && !modelPending && recording==null && !CountingDown;
    int RemainingRotation => replay==null && source!=null ? source.FrameRotation : 0;
    bool SwapAxes => RemainingRotation==90 || RemainingRotation==270;
    int PreviewWidth => SwapAxes ? preview.height : preview.width;
    int PreviewHeight => SwapAxes ? preview.width : preview.height;

    void EditCamera()
    {
        draft=cameraRequest;
        draftMirror=mirror;
        settingsPanel=SettingsPanel.Camera;
    }

    // 変更はまとめて初回推論で検証する。 / Validate both choices in one tracker switch.
    void EditInference()
    {
        draftInference=requestedInference;
        settingsPanel=SettingsPanel.Inference;
    }

    // 端末を持ち替えたら、集計区間と姿勢の履歴を分ける。
    // Split timing windows and tracking history when the input orientation changes.
    void UpdateCameraInfo(double now)
    {
        if(sensorWidth==source.SensorWidth && sensorHeight==source.SensorHeight &&
           rotation==source.Rotation && sensorFlip==source.VerticallyMirrored) return;
        performance.Finish(now);
        sensorWidth=source.SensorWidth;
        sensorHeight=source.SensorHeight;
        sensorFlip=source.VerticallyMirrored;
        rotation=source.Rotation;
        ResetReference();
        if(tracker!=null) RefreshCameraInfo();
        notice=$"{sensorWidth}x{sensorHeight} / {rotation}° / {cameraRequest.Method}";
        noticeUntil=Time.realtimeSinceStartupAsDouble+4;
    }

    // ログと録画で要求先と起動した推論器を区別する。 / Keep requests separate from the active delegate.
    void RefreshCameraInfo()
    {
        performance.CameraInfo=$"Request={cameraRequest.Dimensions}@{cameraRequest.Rate} Input={sensorWidth}x{sensorHeight} Rotation={rotation} FlipY={sensorFlip} Rotate={cameraRequest.Method} Output={PreviewWidth}x{PreviewHeight} RequestedDelegate={requestedInference.Backend} Delegate={BackendLabel}";
        Debug.Log("PoseLab: Camera "+performance.CameraInfo);
    }

    // 座標回転時の表示だけを回し、ミラーは正立後の左右に適用する。
    // Rotate the preview about its center. Mirror horizontally in upright space.
    void DrawCameraImage(Rect area)
    {
        var saved=GUI.matrix;
        int angle=RemainingRotation;
        bool flipX=mirror && !SwapAxes;
        bool flipY=(replay==null) ^ (mirror && SwapAxes);
        if(angle!=0)
        {
            Vector2 center=area.center;
            if(SwapAxes) area.size=new Vector2(area.height,area.width);
            area.center=center;
            GUI.matrix=saved*Matrix4x4.TRS(center,Quaternion.Euler(0,0,angle),Vector3.one)
                *Matrix4x4.Translate(-center);
        }
        GUI.DrawTextureWithTexCoords(area,preview,new Rect(flipX ? 1 : 0,flipY ? 1 : 0,flipX ? -1 : 1,flipY ? -1 : 1));
        GUI.matrix=saved;
    }

    // PC とスマホで同じ設定を使用。 / Shared controls for desktop and phone.
    void DrawLiveSettings(bool phone)
    {
        float w=phone ? Mathf.Min(620,phoneW-16) : 560;
        float left=((phone ? phoneW : 1120)-w)/2;
        float top=((phone ? phoneH : 710)-360)/2;
        float half=(w-8)/2;
        void Info(float y,string text,Color color,int size=16)
        {
            if(phone) Caption(new Rect(left,top+y,w,31),text,color,size,true);
            else Text(left,top+y,text,color,size,w);
        }
        bool Button(int row,int col,string text,Color? color=null)
        {
            var r=new Rect(left+(col==1 ? half+8 : 0),top+102+row*56,col<0 ? w : half,48);
            if(phone) return Tap(r,text,color);
            var saved=GUI.backgroundColor;
            if(color==Mint) GUI.backgroundColor=Mint;
            bool clicked=GUI.Button(r,text);
            GUI.backgroundColor=saved;
            return clicked;
        }
        if(settingsPanel==SettingsPanel.Inference)
        {
            Info(0,"Inference settings",Ink,20);
            Info(34,$"Active: {liveModel} / {BackendLabel}",Sky);
            Info(64,"Pose model",Dim);
            if(Button(0,0,"Full",draftInference.Model==PoseModelVariant.Full ? Mint : Dim)) draftInference.Model=PoseModelVariant.Full;
            if(Button(0,1,"Lite",draftInference.Model==PoseModelVariant.Lite ? Mint : Dim)) draftInference.Model=PoseModelVariant.Lite;
            if(SupportsGpuTrial)
            {
                if(Button(1,0,"CPU",draftInference.Backend==PoseBackend.CPU ? Mint : Dim)) draftInference.Backend=PoseBackend.CPU;
                if(Button(1,1,"GPU",draftInference.Backend==PoseBackend.GPU ? Mint : Dim)) draftInference.Backend=PoseBackend.GPU;
            }
            else Info(166,"CPU only on this platform",Dim);
            Info(220,$"Selected: {draftInference.Model} / {draftInference.Backend}",Mint);
            if(Button(3,0,"Cancel")) settingsPanel=SettingsPanel.None;
            if(Button(3,1,"Apply",Mint) && CanEditInference)
            {
                inference.Request(draftInference);
                if(!modelPending) RefreshCameraInfo();
                settingsPanel=SettingsPanel.None;
                mobilePage=MobilePage.Views;
            }
            return;
        }

        Info(0,"Camera settings",Ink,20);
        Info(34,$"Requested: {cameraRequest.Dimensions} @ {cameraRequest.Rate} fps   /   {cameraRequest.Method}",Dim);
        Info(64,preview ? $"Input {sensorWidth}x{sensorHeight}   /   {rotation}°   /   View {PreviewWidth}x{PreviewHeight}" : status,Sky);
        if(Button(0,0,"Request size: "+draft.Dimensions)) draft.size=(draft.size+1)%CameraSizes.Length;
        if(Button(0,1,"Request fps: "+draft.Rate)) draft.rate=(draft.rate+1)%CameraRates.Length;
        if(Button(1,0,"Rotate: "+draft.Method,Sky)) draft.points=!draft.points;
        if(Button(1,1,draftMirror ? "Mirror ON" : "Mirror OFF")) draftMirror=!draftMirror;
        if(Button(2,-1,"Defaults")) { draft=default; draftMirror=true; }
        bool reopen=source==null || draft.size!=cameraRequest.size ||
            draft.rate!=cameraRequest.rate || draft.points!=cameraRequest.points;
        Info(327,draft.points ? "Experimental: rotate landmarks after inference" :
            "Pixels: turn the image upright before inference",draft.points ? Gold : Dim,14);
        if(Button(3,0,"Cancel")) settingsPanel=SettingsPanel.None;
        if(Button(3,1,reopen ? "Apply + restart" : "Apply",Mint))
        {
            mirror=draftMirror;
            cameraRequest=draft;
            settingsPanel=SettingsPanel.None;
            mobilePage=MobilePage.Views;
            if(reopen) StartCoroutine(Open(0,true));
        }
    }
}
