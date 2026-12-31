using System;
using UnityEngine;

namespace LibMotionCap
{
    // Borrowed RGBA32 texture. Row zero is the top of the image for MediaPipe.
    public interface IVideoSource : IDisposable
    {
        /// <summary>
        /// 新しい画像とミリ秒単位の時刻を返す。画像を保持する場合はコピーする。
        /// <para>Returns a fresh frame and its timestamp in milliseconds. Copy the borrowed texture to retain it.</para>
        /// </summary>
        bool TryRead(out Texture2D frame, out long milliseconds);
    }

    public enum CameraFacing { Front, Back }
    public enum CameraRotationMode { Pixels, Points }

    [Serializable]
    public struct CameraSettings
    {
        public CameraFacing Facing;
        public string DeviceName;
        public int Width, Height, Fps;
        public CameraRotationMode Rotation;
        public static CameraSettings Default => new CameraSettings {
            Facing=CameraFacing.Front, Width=640, Height=480, Fps=30
        };
    }

    public struct CameraInfo
    {
        public string DeviceName;
        public bool IsFrontFacing, VerticallyMirrored;
        public int SensorWidth, SensorHeight, OutputWidth, OutputHeight, Rotation;
    }

    // 画像の所有者は入力元。Rotation は推論後にも必要な時計回りの補正角。
    // The source owns the texture. Rotation is the remaining clockwise correction.
    public struct VideoFrame
    {
        public Texture2D Texture;
        public long TimestampMs;
        public int Rotation;
    }

    public sealed class CameraFrames : IVideoSource
    {
        readonly WebCamTexture camera;
        readonly bool rotatePixels;
        Texture2D texture;
        Color32[] input, output;
        public string DeviceName { get; }
        public CameraInfo Info { get; private set; }
        readonly bool front;
        public int Rotation { get; private set; }
        // 残っている時計回りの補正角。 / Clockwise correction still needed by the consumer.
        public int FrameRotation => rotatePixels ? 0 : Rotation;
        public int SensorWidth { get; private set; }
        public int SensorHeight { get; private set; }
        public bool VerticallyMirrored { get; private set; }
        public double ReadSeconds { get; private set; }
        public double OrientSeconds { get; private set; }
        public double SetSeconds { get; private set; }
        public double ApplySeconds { get; private set; }

        /// <summary>
        /// 権限取得後に指定方向の最初のカメラを開く。反対側への自動切替はしない。
        /// <para>After permission is granted, open the first matching camera without switching sides.</para>
        /// </summary>
        /// <exception cref="InvalidOperationException">No camera matches the requested facing.</exception>
        public static CameraFrames Open(CameraFacing facing, int width=640, int height=480,
            int fps=30, bool rotatePixels=true)
            => Open(new CameraSettings { Facing=facing, Width=width, Height=height, Fps=fps,
                Rotation=rotatePixels ? CameraRotationMode.Pixels : CameraRotationMode.Points });

        // 名前を優先し、指定がない場合だけ向きで選択する。
        // An explicit device name takes precedence over the facing preference.
        public static CameraFrames Open(CameraSettings settings)
        {
            bool named=!string.IsNullOrEmpty(settings.DeviceName);
            if ((!named && settings.Facing!=CameraFacing.Front && settings.Facing!=CameraFacing.Back) ||
                (settings.Rotation!=CameraRotationMode.Pixels && settings.Rotation!=CameraRotationMode.Points) ||
                settings.Width<0 || settings.Height<0 || settings.Fps<0)
                throw new ArgumentOutOfRangeException(nameof(settings));
            foreach (var device in WebCamTexture.devices)
            {
                if (named ? device.name==settings.DeviceName : device.isFrontFacing==(settings.Facing==CameraFacing.Front))
                    return new CameraFrames(device.name,settings.Width,settings.Height,settings.Fps,
                        settings.Rotation==CameraRotationMode.Pixels,device.isFrontFacing);
            }
            throw new InvalidOperationException($"No matching camera available: {(named ? settings.DeviceName : settings.Facing.ToString())}");
        }

        /// <summary>
        /// 指定したカメラの取り込みを開始する。
        /// <para>Starts capture on the selected camera.</para>
        /// </summary>
        public CameraFrames(string device) : this(device,640,480,30) { }

        // 0 は端末任せ。実際のサイズは初回取得後に確認する。
        // Zero leaves a request unspecified. Inspect the actual dimensions after acquisition.
        public CameraFrames(string device,int width,int height,int fps,bool rotatePixels=true)
            : this(device,width,height,fps,rotatePixels,IsFront(device)) { }

        static bool IsFront(string name)
        {
            foreach(var device in WebCamTexture.devices)
                if(device.name==name) return device.isFrontFacing;
            return false;
        }

        CameraFrames(string device,int width,int height,int fps,bool rotatePixels,bool front)
        {
            this.front=front;
            Info=new CameraInfo { DeviceName=device, IsFrontFacing=front };
            this.rotatePixels = rotatePixels;
            DeviceName = device;
            camera = new WebCamTexture(device,width,height,fps);
            try { camera.Play(); }
            catch { Dispose(); throw; }
        }

        public bool TryRead(out VideoFrame video)
        {
            bool fresh=TryRead(out var texture,out long ms);
            video=fresh ? new VideoFrame { Texture=texture, TimestampMs=ms, Rotation=FrameRotation } : default;
            return fresh;
        }

        /// <summary>
        /// カメラの向きを補正し、上の行から並ぶ再利用テクスチャに書き込む。新しい画像がなければ false。
        /// <para>Writes a top-row-first image. When rotation is deferred, apply FrameRotation after inference.</para>
        /// </summary>
        public bool TryRead(out Texture2D frame, out long milliseconds)
        {
            milliseconds = (long)(Time.realtimeSinceStartupAsDouble * 1000);
            frame = null;
            int w = camera.width, h = camera.height;
            if (!camera.didUpdateThisFrame || w <= 16 || h <= 16) return false;
            SensorWidth=w;
            SensorHeight=h;
            Rotation = camera.videoRotationAngle;
            int angle=rotatePixels ? Rotation : 0;
            bool swap = angle == 90 || angle == 270;
            int width = swap ? h : w, height = swap ? w : h;
            if (!texture || texture.width != width || texture.height != height)
            {
                if (texture) UnityEngine.Object.Destroy(texture);
                texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
                input = new Color32[w * h];
                output = new Color32[w * h];
            }
            double start=Time.realtimeSinceStartupAsDouble;
            camera.GetPixels32(input);
            double read=Time.realtimeSinceStartupAsDouble;
            bool flip = VerticallyMirrored = camera.videoVerticallyMirrored;
            for (int y = 0; y < h; y++)
            {
                int src = (flip ? y : h - 1 - y) * w;
                if (angle == 0)
                {
                    Array.Copy(input, src, output, y * w, w);
                    continue;
                }
                int dst = angle == 90 ? h - 1 - y :
                          angle == 270 ? (w - 1) * h + y : w * h - 1 - y * w;
                int step = angle == 90 ? h : angle == 270 ? -h : -1;
                for (int x = 0; x < w; x++, dst += step) output[dst] = input[src + x];
            }
            double oriented=Time.realtimeSinceStartupAsDouble;
            texture.SetPixels32(output);
            double set=Time.realtimeSinceStartupAsDouble;
            texture.Apply(false);
            ReadSeconds=read-start;
            OrientSeconds=oriented-read;
            SetSeconds=set-oriented;
            ApplySeconds=Time.realtimeSinceStartupAsDouble-set;
            bool portrait=Rotation==90 || Rotation==270;
            Info=new CameraInfo { DeviceName=DeviceName, IsFrontFacing=front, SensorWidth=w,
                SensorHeight=h, OutputWidth=portrait ? h : w, OutputHeight=portrait ? w : h,
                Rotation=Rotation, VerticallyMirrored=flip };
            frame = texture;
            return true;
        }

        /// <summary>
        /// 撮影を停止し、カメラと変換用テクスチャを解放する。
        /// <para>Stops capture and releases both camera and conversion textures.</para>
        /// </summary>
        public void Dispose()
        {
            if (camera && camera.isPlaying) camera.Stop();
            if (camera) UnityEngine.Object.Destroy(camera);
            if (texture) UnityEngine.Object.Destroy(texture);
        }
    }
}
