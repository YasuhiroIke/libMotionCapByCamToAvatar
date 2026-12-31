using System;
using System.IO;
using LibMotionCap;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// 同じシーンと推定処理を使い、操作と配置だけを変更する。
// Shares the scene and tracking pipeline with the desktop layout.
public sealed partial class PoseLab
{
    enum LayoutMode { Auto, Desktop, Mobile }
    enum MobilePage { Views, Clips, Settings, Tracking }

    [SerializeField, Tooltip("Auto selects Mobile on phones. Choose Mobile to preview in the Editor.")]
    LayoutMode layout;
    bool MobileLayout => layout==LayoutMode.Mobile || (layout==LayoutMode.Auto && Application.isMobilePlatform);
    MobilePage mobilePage;
    int mobileAvatar=1;
    GUIStyle phoneText;
    readonly GUIContent phoneContent=new GUIContent();
    double noticeUntil;
    static readonly Color PhoneBase=new Color32(10,20,32,255);
    static readonly Color PhoneButton=new Color32(40,65,88,255);
    static readonly Color Coral=new Color32(255,122,110,255);
    Rect phoneArea;
    float phoneScale, phoneW, phoneH;
    Vector2 pressAt, pointerAt;
    bool pointerHeld, tapped, draggingTimeline, wasMobile;
    string mobileError;

#if UNITY_ANDROID && !UNITY_EDITOR
    AndroidJavaObject exportWorker;
    int exportStatus;

    // Unity 側は完了確認のみ。 / Keep file I/O on the Android worker.
    void StartExport(string folder)
    {
        exportStatus=0;
        try
        {
            using var player=new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity=player.GetStatic<AndroidJavaObject>("currentActivity");
            exportWorker=new AndroidJavaObject("poselab.PoseLabExport",activity,folder);
            exportWorker.Call("start");
        }
        catch(Exception ex)
        {
            ReleaseExport();
            exportStatus=-1;
            Debug.LogException(ex);
        }
    }

    void ReleaseExport()
    {
        exportWorker?.Dispose();
        exportWorker=null;
    }

    void PollExport()
    {
        if(exportWorker==null) return;
        try { exportStatus=exportWorker.Call<int>("getStatus"); }
        catch(Exception ex) { exportStatus=-1; Debug.LogException(ex); }
        if(exportStatus!=0) ReleaseExport();
    }
#endif

    // 座標系はセーフエリアの左上原点。回転中のタップを新しい操作に流用しない。
    // Use safe-area coordinates and cancel touches when the viewport changes.
    void SetPhoneArea(Rect area)
    {
        if(area==phoneArea) return;
        pointerHeld=tapped=draggingTimeline=false;
        phoneArea=area;
        phoneScale=Mathf.Min(area.width,area.height)/390f;
        phoneW=area.width/phoneScale;
        phoneH=area.height/phoneScale;
    }

    // 新 Input System ではプレイヤーの IMGUI イベントに依存しない。
    // Poll touches or the Editor mouse independently of IMGUI input events.
    void UpdateMobileInput()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        PollExport();
#endif
        tapped=false;
        if(!MobileLayout)
        {
            pointerHeld=draggingTimeline=wasMobile=false;
            return;
        }
        if(!wasMobile)
        {
            wasMobile=true;
            mobilePage=MobilePage.Views;
            fullBody=true;
            if(replay!=null && !compare)
            {
                replay.PrepareComparison(trial,Rates[rate]);
                compare=true;
                ShowReplay();
            }
            if(avatarMode==0) avatarMode=mobileAvatar;
        }
        Rect area=Screen.safeArea;
        if(area.width<=0 || area.height<=0) area=new Rect(0,0,Screen.width,Screen.height);
        area.y=Screen.height-area.yMax;
        SetPhoneArea(area);
#if ENABLE_INPUT_SYSTEM
        if(!Application.isFocused)
        {
            pointerHeld=draggingTimeline=false;
            return;
        }
        ReadMobileDevice(Screen.height);
#else
        Vector2 pos=Input.mousePosition;
        ReadPointer(new Vector2(pos.x,Screen.height-pos.y),Input.GetMouseButtonDown(0),
            Input.GetMouseButtonUp(0),Input.GetMouseButton(0),false);
#endif
    }

#if ENABLE_INPUT_SYSTEM
    // マウスの移動が同時に届いても主タッチを優先する。
    // Prefer the active touch even if a mouse also moved this frame.
    void ReadMobileDevice(float screenHeight)
    {
        var touch=Touchscreen.current;
        var phase=touch?.primaryTouch.phase.ReadValue() ?? UnityEngine.InputSystem.TouchPhase.None;
        if(phase!=UnityEngine.InputSystem.TouchPhase.None)
        {
            var p=touch.primaryTouch.position.ReadValue();
            ReadPointer(new Vector2(p.x,screenHeight-p.y),
                phase==UnityEngine.InputSystem.TouchPhase.Began || touch.press.wasPressedThisFrame,
                phase==UnityEngine.InputSystem.TouchPhase.Ended,touch.press.isPressed,
                phase==UnityEngine.InputSystem.TouchPhase.Canceled);
            return;
        }
        var mouse=Mouse.current;
        if(mouse==null) { pointerHeld=draggingTimeline=false; return; }
        var pos=mouse.position.ReadValue();
        ReadPointer(new Vector2(pos.x,screenHeight-pos.y),mouse.leftButton.wasPressedThisFrame,
            mouse.leftButton.wasReleasedThisFrame,mouse.leftButton.isPressed,false);
    }
#endif

    // 押下と解放が同じボタンに収まった場合だけ確定する。
    // A tap must start and end inside the same button.
    void ReadPointer(Vector2 pixels,bool down,bool up,bool held,bool cancelled)
    {
        pointerAt=(pixels-phoneArea.position)/phoneScale;
        if(down)
        {
            pressAt=pointerAt;
            pointerHeld=phoneArea.Contains(pixels);
            draggingTimeline=pointerHeld && replay!=null && mobilePage==MobilePage.Views && Timeline.Contains(pressAt);
        }
        if(cancelled || (!up && !held))
        {
            pointerHeld=draggingTimeline=false;
            return;
        }
        if(draggingTimeline && replay!=null)
        {
            int f=Mathf.RoundToInt(Mathf.InverseLerp(Timeline.xMin,Timeline.xMax,pointerAt.x)*(replay.Count-1));
            replay.Seek(f);
            ShowReplay();
        }
        if(up)
        {
            tapped=pointerHeld && !draggingTimeline;
            pointerHeld=draggingTimeline=false;
        }
    }

    // セーフエリア外の余白とデスクトップ側の描画状態を分離する。
    // Restore the GUI transform even when loading a recording fails.
    void DrawMobile()
    {
        if(phoneScale<=0) return;
        var saved=GUI.matrix;
        try
        {
            phoneText ??= new GUIStyle(GUI.skin.label) {
                alignment=TextAnchor.MiddleCenter,clipping=TextClipping.Clip,
                wordWrap=false,padding=new RectOffset(),margin=new RectOffset()
            };
            GUI.matrix=Matrix4x4.TRS(phoneArea.position,Quaternion.identity,Vector3.one*phoneScale);
            Box(new Rect(0,0,phoneW,phoneH),PhoneBase);
            if(settingsPanel!=SettingsPanel.None) DrawLiveSettings(true);
            else if(mobilePage==MobilePage.Views) PhoneViews();
            else PhonePanel();
        }
        catch(Exception ex)
        {
            StorageError(ex);
            mobileError=notice;
        }
        finally
        {
            tapped=false;
            GUI.matrix=saved;
        }
    }

    void Caption(Rect r,string text,Color color,int size=15,bool bold=false)
    {
        phoneText.normal.textColor=color;
        phoneText.fontStyle=bold ? FontStyle.Bold : FontStyle.Normal;
        phoneText.fontSize=size;
        phoneContent.text=text;
        float width=phoneText.CalcSize(phoneContent).x;
        if(width>r.width-6) phoneText.fontSize=Mathf.Max(10,Mathf.FloorToInt(size*(r.width-6)/width));
        GUI.Label(r,phoneContent,phoneText);
    }

    bool Tap(Rect r,string text,Color? accent=null,bool enabled=true)
    {
        bool inside=r.Contains(pressAt) && r.Contains(pointerAt);
        var background=accent ?? PhoneButton;
        if(pointerHeld && inside && enabled) background=Color.Lerp(background,Color.white,.25f);
        Box(r,enabled ? background : Panel);
        Caption(r,text,!enabled ? Dim : accent.HasValue ? PhoneBase : Ink,16,true);
        if(!enabled || !tapped || !inside) return false;
        tapped=false;
        mobileError=null;
        return true;
    }

    static Rect FitInside(Rect bounds,float aspect)
    {
        float h=Mathf.Min(bounds.height,bounds.width/aspect);
        var r=new Rect(0,0,h*aspect,h);
        r.center=bounds.center;
        return r;
    }

    // 縦持ちは上下2段、横持ちは3列。両方のアバターを常に同時に表示する。
    // Keep front and side visible together in both orientations.
    void PhoneViews()
    {
        bool playingClip=replay!=null;
        bool capturing=CountingDown || recording!=null;
        string state=playingClip ? $"#{replay.Index}   {replay.Current.ms/1000f:0.0}s" :
            recording!=null ? $"REC  {recording.Elapsed/1000f:0.0}s" : CountingDown ? "TIMER" : "LIVE";
        Caption(new Rect(8,0,106,36),state,capturing ? Coral : Mint,17,true);
        Caption(new Rect(114,0,phoneW-224,36),playingClip ? replay.SourceLabel : modelPending ? "Switching..." : status,visible ? Ink : Gold,16,true);
        Caption(new Rect(phoneW-110,0,102,36),playingClip ? (rate==0 ? "All frames" : Rates[rate]+" fps") : $"{liveModel} {BackendLabel} {fps:0.0} fps",Sky,16,true);

        float bottom=phoneH-(playingClip ? 112 : 64);
        float h=bottom-72;
        float w=phoneW-16;
        bool portrait=phoneH>phoneW;
        float cameraH=portrait ? Mathf.Max(h*.42f,Mathf.Min(h*.55f,h-w*.62f)) : h;
        float cameraW=portrait ? w : (w-12)*.38f;
        var feed=new Rect(8,36,cameraW,cameraH);
        float x=portrait ? 8 : feed.xMax+6;
        float y=portrait ? feed.yMax+6 : 36;
        float half=(phoneW-x-14)/2;
        var front=new Rect(x,y,half,36+h-y);
        var side=new Rect(x+half+6,y,half,front.height);
        if(playingClip) body.Update(replay.Comparison,replay.Index,assistedBody,trial==LimbComparison.Mode.Rays);
        Box(feed,Panel);
        if(preview)
        {
            var image=FitInside(feed,(float)PreviewWidth/PreviewHeight);
            DrawCameraImage(image);
            if(playingClip) DrawBody(image,true,false);
            else Skeleton(image,true,false,false);
        }
        else Caption(feed,status,Gold,19);
        PhoneView(front,false);
        PhoneView(side,true);

        string hint=avatarMode==0 ? "Skeleton" : HumanPreview.ModeName(avatarMode);
        if(avatarMode!=0)
        {
            bool ready=playingClip ? replay.Comparison[replay.Index,0].ready : mannequin?.NeutralReady==true;
            bool needsNeutral=(!playingClip || replay.Reference!=LimbComparison.Reference.Off) && !ready;
            hint+="   /   "+rootMode;
            if(rootMode!=RootMotionMode.InPlace && mannequin?.RootReady!=true) hint+="   /   Stand still";
            else if(needsNeutral) hint+="   /   Arms down";
            else hint+="   /   "+((playingClip ? plantFeet : liveFeet) ? "Foot Lock ON" : "Foot Lock OFF");
        }
        if(!playingClip && !capturing && notice.Length>0 && Time.realtimeSinceStartupAsDouble<noticeUntil) hint=notice;
        if(timedStart>=0) hint=RecordingCue(Time.realtimeSinceStartupAsDouble-timedStart);
        Caption(new Rect(8,bottom-36,w,36),mobileError ?? hint,mobileError!=null ? Coral : capturing ? Gold : Mint,capturing ? 21 : 15,true);
        if(playingClip) ReplayBar();
        else CaptureBar(capturing);
    }

    void PhoneView(Rect r,bool side)
    {
        Box(r,Panel);
        Caption(new Rect(r.x,r.y,r.width,22),side ? "SIDE" : "FRONT",Sky,12,true);
        r.yMin+=22;
        var target=FitInside(r,282f/346f);
        if(avatarMode==0)
        {
            if(compare) DrawBody(target,false,side);
            else Skeleton(target,false,side,Calibrated);
        }
        else if(mannequin?.Visible==true && mannequin.Mode==avatarMode)
        {
            bool flip=mirror && !side;
            GUI.DrawTextureWithTexCoords(target,mannequin.View(side),new Rect(flip ? 1 : 0,0,flip ? -1 : 1,1));
        }
        else Caption(r,"Waiting for pose",Dim);
    }

    Rect Bar(int i,int count)
    {
        float step=(phoneW-10)/count;
        return new Rect(8+i*step,phoneH-60,step-6,52);
    }

    // 録画中にカメラや再生を誤って切り替えないようにする。
    // Keep capture controls available without allowing a camera or clip switch.
    void CaptureBar(bool capturing)
    {
        bool ready=source!=null && preview && !requesting && !modelPending;
        if(capturing)
        {
            if(Tap(Bar(0,1),CountingDown ? "Cancel timer" : "Stop recording",Coral)) StopRecording();
            return;
        }
        if(Tap(Bar(0,4),"Record",Coral,ready)) ToggleRecording();
        if(Tap(Bar(1,4),"5s + 30s",null,ready)) StartTimer();
        if(Tap(Bar(2,4),"Clips",null,!requesting))
        {
            Refresh();
#if UNITY_ANDROID && !UNITY_EDITOR
            exportStatus=0;
#endif
            mobilePage=MobilePage.Clips;
        }
        if(Tap(Bar(3,4),"Settings",Mint)) mobilePage=MobilePage.Settings;
    }

    Rect Timeline => new Rect(20,phoneH-110,phoneW-40,46);

    void ReplayBar()
    {
        var rail=Timeline;
        float x=Mathf.Lerp(rail.xMin,rail.xMax,(float)replay.Index/Math.Max(1,replay.Count-1));
        Box(new Rect(rail.x,rail.center.y-3,rail.width,6),PhoneButton);
        Box(new Rect(rail.x,rail.center.y-3,x-rail.x,6),Mint);
        Box(new Rect(x-6,rail.center.y-12,12,24),Mint);
        if(Tap(Bar(0,5),"Live")) { StartCoroutine(Open(0)); return; }
        if(Tap(Bar(1,5),"-1")) { replay.Seek(replay.Index-1); ShowReplay(); }
        if(Tap(Bar(2,5),replay.Playing ? "Pause" : "Play",Mint)) replay.Toggle();
        if(Tap(Bar(3,5),"+1")) { replay.Seek(replay.Index+1); ShowReplay(); }
        if(Tap(Bar(4,5),"Settings")) mobilePage=MobilePage.Settings;
    }

    // 狭い画面でもスクロールなしで届くように、設定を2ページに分ける。
    // Keep each settings page within reach without scrolling.
    void PhonePanel()
    {
        bool clips=mobilePage==MobilePage.Clips;
        bool ik=mobilePage==MobilePage.Tracking;
        float width=Mathf.Min(620,phoneW-16);
        float left=(phoneW-width)/2;
        float top=(phoneH-360)/2;
        float step=(width+8)/2;
        Rect Cell(int i)=>new Rect(left+(i%2)*step,top+55+58*(i/2),step-8,50);
        string title=clips ? "Recordings" : ik ? "Replay tracking" : replay==null ? "Live settings" : "Replay settings";
        Caption(new Rect(left,top,width,46),title,Ink,21,true);
        bool exporting=false;
        if(clips)
        {
            bool any=sessions.Length!=0;
#if UNITY_ANDROID && !UNITY_EDITOR
            exporting=exportWorker!=null;
            int previous=selected;
#endif
            Caption(new Rect(left,top+56,width,50),any ? Path.GetFileName(sessions[selected]) : "No recordings yet",Sky,18);
            if(Tap(Cell(2),"Older",null,!exporting && sessions.Length>1)) selected=(selected+1)%sessions.Length;
            if(Tap(Cell(3),"Newer",null,!exporting && sessions.Length>1)) selected=(selected+sessions.Length-1)%sessions.Length;
            if(Tap(new Rect(left,top+171,width,50),"Replay",Mint,any && !exporting))
            {
                OpenReplay(true);
                mobilePage=MobilePage.Views;
                return;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            if(previous!=selected) exportStatus=0;
            if(Tap(new Rect(left,top+229,width,50),exporting ? "Exporting..." : "Export to Downloads",
                Sky,any && !exporting && recording==null && !CountingDown))
                StartExport(sessions[selected]);
            if(exportStatus!=0 && mobileError==null)
                Caption(new Rect(left,top+339,width,22),exportStatus>0 ? "ZIP saved to Downloads" :
                    "Export failed. Check free space and retry.",exportStatus>0 ? Mint : Coral,14);
#endif
        }
        else if(ik)
        {
            bool rebuild=false;
            if(Tap(Cell(0),"Source: "+replay.SourceLabel,null,replay.Cache.Available))
            {
                replay.Cache.Next();
                rebuild=true;
            }
            if(Tap(Cell(1),rate==0 ? "All frames" : Rates[rate]+" fps"))
            {
                rate=(rate+1)%Rates.Length;
                rebuild=true;
            }
            if(Tap(Cell(2),replay.Lookahead ? "Lookahead ON" : "Lookahead OFF"))
            {
                replay.Lookahead=!replay.Lookahead;
                rebuild=true;
            }
            if(Tap(Cell(3),assistedBody ? "XY + Z" : "XY")) assistedBody=!assistedBody;
            if(Tap(Cell(4),replay.UseMakeHuman ? "MakeHuman" : "Estimated"))
            {
                replay.UseMakeHuman=!replay.UseMakeHuman;
                rebuild=true;
            }
            if(Tap(Cell(5),replay.Standing ? "Stance ON" : "Stance OFF"))
            {
                replay.Standing=!replay.Standing;
                rebuild=true;
            }
            if(Tap(Cell(6),"Neutral: "+replay.Reference))
            {
                replay.Reference=(LimbComparison.Reference)(((int)replay.Reference+1)%3);
                rebuild=true;
            }
            if(Tap(Cell(7),replay.CorrectSides ? "L/R ON" : "L/R OFF"))
            {
                replay.CorrectSides=!replay.CorrectSides;
                rebuild=true;
            }
            if(rebuild) RebuildMobileReplay();
        }
        else
        {
            bool liveView=replay==null;
            bool feet=liveView ? liveFeet : plantFeet;
            if(Tap(Cell(0),AvatarLabel))
            {
                NextAvatar();
                if(liveView) mobileAvatar=avatarMode;
            }
            if(Tap(Cell(1),"Root: "+rootMode,null,avatarMode!=0))
                NextRootMode();
            if(Tap(Cell(2),feet ? "Foot Lock ON" : "Foot Lock OFF",feet ? Sky : null,avatarMode!=0))
            {
                if(liveView) liveFeet=!liveFeet;
                else plantFeet=!plantFeet;
            }
            if(Tap(Cell(3),smoothAvatar ? "Smooth ON" : "Smooth OFF",smoothAvatar ? Sky : null,avatarMode!=0))
                smoothAvatar=!smoothAvatar;
            bool interp=!liveView && replay.Lookahead;
            if(Tap(Cell(4),interp ? (interpolateAvatar ? "Interp ON" : "Interp OFF") : "Blend: "+liveBlend,null,avatarMode!=0))
            {
                if(interp) interpolateAvatar=!interpolateAvatar;
                else liveBlend=(LiveBlend)(((int)liveBlend+1)%3);
            }
            bool lens=liveView ? liveLens : replay.Camera.InverseFocal>0;
            if(Tap(Cell(5),lens ? "Lens: 50 / +10" : "Lens: Ortho"))
            {
                if(liveView) { liveLens=!liveLens; ResetReference(); }
                else
                {
                    perspective=!lens;
                    appliedFov=50;
                    replay.Camera=perspective ? new PoseCamera(50,10) : default;
                    RebuildMobileReplay();
                }
            }
            if(liveView)
            {
                if(Tap(Cell(6),"Inference settings",Sky,CanEditInference)) EditInference();
                if(Tap(Cell(7),"Camera settings",Sky,CanConfigure)) EditCamera();
            }
            else
            {
                if(Tap(Cell(6),"Tracking settings")) mobilePage=MobilePage.Tracking;
                if(Tap(Cell(7),trial.ToString()))
                {
                    trial=(LimbComparison.Mode)(((int)trial+1)%Enum.GetValues(typeof(LimbComparison.Mode)).Length);
                    RebuildMobileReplay();
                }
            }
        }
        if(mobileError!=null) Caption(new Rect(left,top+339,width,22),mobileError,Coral,13);
        bool reset=!clips && !ik && replay==null;
        float third=(width+8)/3;
        Rect ActionCell(int i)=>new Rect(left+i*third,top+287,third-8,50);
        if(reset && Tap(ActionCell(0),source==null ? "Retry camera" : "Next camera",null,!requesting && !modelPending))
            StartCoroutine(Open(source==null ? 0 : 1));
        if(reset && Tap(ActionCell(1),"Reset",null,source!=null))
        {
            ResetReference();
            notice="";
            mobilePage=MobilePage.Views;
        }
        if(Tap(reset ? ActionCell(2) : new Rect(left,top+287,width,50),ik ? "Back" : "Done",Mint,!exporting))
            mobilePage=ik ? MobilePage.Settings : MobilePage.Views;
    }

    // 設定変更で停止したコマの検出状態と映像も同期する。
    // Refresh the paused frame after changing replay settings.
    void RebuildMobileReplay()
    {
        replay.PrepareComparison(trial,Rates[rate]);
        ShowReplay();
    }
}
