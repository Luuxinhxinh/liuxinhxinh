using System.IO;
using ScreenRecorderLib;

namespace DynamicIsland.Services;

/// <summary>Records the main monitor to MP4 (H.264) with system sound and/or microphone.</summary>
public sealed class ScreenRecording
{
    private Recorder? _recorder;

    public bool IsRecording { get; private set; }
    public DateTime StartedAt { get; private set; }

    /// <summary>Path of the finished file, or null + error text.</summary>
    public event Action<string?, string?>? Finished;

    public static string VideosFolder
    {
        get
        {
            var custom = Settings.Current.RecordFolder;
            if (!string.IsNullOrWhiteSpace(custom))
            {
                try { Directory.CreateDirectory(custom); return custom; } catch { }
            }
            var root = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            var dir = Path.Combine(root, "Dynamic Island");          // folder from before the rename
            if (!Directory.Exists(dir)) dir = Path.Combine(root, "Atoll");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static List<string> GetSystemAudioDevices()
    {
        try { return Recorder.GetSystemAudioLoopbackDevices().Select(d => d.FriendlyName).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList(); }
        catch { return []; }
    }

    public static List<string> GetMicDevices()
    {
        try { return Recorder.GetSystemAudioCaptureDevices().Select(d => d.FriendlyName).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList(); }
        catch { return []; }
    }

    public void Start(
        bool systemAudio,
        bool microphone,
        int fps = 30,
        bool showCursor = true,
        bool highlightClicks = false,
        string? micDevice = null,
        string? sysDevice = null,
        System.Drawing.Rectangle? region = null)
    {
        if (IsRecording) return;

        var displaySrc = new DisplayRecordingSource(DisplayRecordingSource.MainMonitor);
        if (region is System.Drawing.Rectangle r && r.Width >= 16 && r.Height >= 16)
        {
            // Ensure even dimensions for H.264 encoder
            int w = r.Width & ~1;
            int h = r.Height & ~1;
            displaySrc.SourceRect = new ScreenRect(r.Left, r.Top, w, h);
        }
        var sources = new SourceOptions
        {
            RecordingSources = { displaySrc },
        };
        var audio = new AudioOptions { IsAudioEnabled = systemAudio || microphone };
        audio.AudioSources ??= new List<AudioSourceBase>();
        if (systemAudio)
        {
            var outs = Recorder.GetSystemAudioLoopbackDevices();
            var dev = (!string.IsNullOrEmpty(sysDevice) ? outs.FirstOrDefault(d => d.FriendlyName == sysDevice) : null)
                      ?? outs.FirstOrDefault(d => d.IsDefaultDevice) ?? outs.FirstOrDefault();
            if (dev != null) audio.AudioSources.Add(dev);
        }
        if (microphone)
        {
            var mics = Recorder.GetSystemAudioCaptureDevices();
            var mic = (!string.IsNullOrEmpty(micDevice) ? mics.FirstOrDefault(d => d.FriendlyName == micDevice) : null)
                      ?? mics.FirstOrDefault(d => d.IsDefaultDevice) ?? mics.FirstOrDefault();
            if (mic != null) audio.AudioSources.Add(mic);
        }
        audio.IsAudioEnabled = audio.AudioSources.Count > 0;

        var options = new RecorderOptions
        {
            SourceOptions = sources,
            AudioOptions = audio,
            VideoEncoderOptions = new VideoEncoderOptions
            {
                Framerate = Math.Clamp(fps, 15, 60),
                IsFixedFramerate = false,
                IsHardwareEncodingEnabled = true,
                Quality = 80,
                Encoder = new H264VideoEncoder
                {
                    BitrateMode = H264BitrateControlMode.Quality,
                    EncoderProfile = H264Profile.High,
                },
            },
            MouseOptions = new MouseOptions
            {
                IsMousePointerEnabled = showCursor,
                IsMouseClicksDetected = highlightClicks,
                MouseLeftClickDetectionColor = "#FFD60A",
                MouseRightClickDetectionColor = "#0A84FF",
                MouseClickDetectionRadius = 26,
            },
        };

        _recorder = Recorder.CreateRecorder(options);
        _recorder.OnRecordingComplete += (_, e) => Done(e.FilePath, null);
        _recorder.OnRecordingFailed += (_, e) => Done(null, e.Error);

        var path = Path.Combine(VideosFolder, "liuxinh_rec_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".mp4");
        StartedAt = DateTime.Now;
        IsRecording = true;
        _recorder.Record(path);
    }

    public void Stop()
    {
        if (!IsRecording) return;
        _recorder?.Stop();
    }

    private void Done(string? path, string? error)
    {
        IsRecording = false;
        var r = _recorder;
        _recorder = null;
        Finished?.Invoke(path, error);
        // never dispose the recorder from inside its own callback - it deadlocks
        Task.Run(async () =>
        {
            await Task.Delay(500);
            try { r?.Dispose(); } catch { /* already disposed */ }
        });
    }
}
