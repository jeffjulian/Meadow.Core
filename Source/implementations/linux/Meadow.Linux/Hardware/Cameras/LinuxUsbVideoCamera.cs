using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Meadow;

/// <summary>
/// Describes a completed Motion JPEG AVI recording from a Linux USB camera.
/// </summary>
/// <param name="OutputPath">The full path of the written AVI file.</param>
/// <param name="Width">The negotiated video width in pixels.</param>
/// <param name="Height">The negotiated video height in pixels.</param>
/// <param name="PixelFormat">The negotiated V4L2 pixel format fourcc.</param>
/// <param name="FrameCount">The number of recorded frames.</param>
/// <param name="FramesPerSecond">The negotiated frame rate used for AVI timing.</param>
/// <param name="Duration">The playback duration represented by the recorded frames and frame rate.</param>
/// <param name="Bytes">The size of the AVI file in bytes.</param>
public sealed record LinuxUsbVideoRecording(
    string OutputPath,
    int Width,
    int Height,
    string PixelFormat,
    int FrameCount,
    double FramesPerSecond,
    TimeSpan Duration,
    long Bytes);

/// <summary>
/// Records Motion JPEG AVI video from a USB Video Class (UVC) camera using the Linux V4L2 streaming API.
/// </summary>
/// <remarks>
/// <para>
/// This recorder uses the Linux MPU's V4L2 capture device directly through libc ioctls and does not use
/// the MCU companion sketch, Arduino Bridge, GStreamer, FFmpeg, or <c>v4l2-ctl</c>.
/// </para>
/// <para>
/// The camera must expose an MJPEG or JPEG V4L2 capture format. Each captured MJPEG frame is stored in a
/// Motion JPEG AVI container without re-encoding. The recorder negotiates the requested frame rate with
/// <c>VIDIOC_S_PARM</c> when the driver supports it. Unsupported formats, missing devices, permission
/// failures, frame timeouts, and cancellation produce explicit exceptions.
/// </para>
/// </remarks>
public sealed class LinuxUsbVideoCamera
{
    /// <summary>
    /// The default Linux V4L2 capture device path.
    /// </summary>
    public const string DefaultDevicePath = LinuxUsbPhotoCamera.DefaultDevicePath;

    /// <summary>
    /// The default requested capture width in pixels.
    /// </summary>
    public const int DefaultWidth = LinuxUsbPhotoCamera.DefaultWidth;

    /// <summary>
    /// The default requested capture height in pixels.
    /// </summary>
    public const int DefaultHeight = LinuxUsbPhotoCamera.DefaultHeight;

    /// <summary>
    /// The default requested recording frame rate.
    /// </summary>
    public const int DefaultFramesPerSecond = 30;

    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(10);

    private readonly string _devicePath;
    private readonly int _requestedWidth;
    private readonly int _requestedHeight;
    private readonly int _requestedFramesPerSecond;

    /// <summary>
    /// Initializes a new instance of the <see cref="LinuxUsbVideoCamera"/> class.
    /// </summary>
    /// <param name="devicePath">The Linux V4L2 capture device path.</param>
    /// <param name="width">The requested capture width in pixels.</param>
    /// <param name="height">The requested capture height in pixels.</param>
    /// <param name="framesPerSecond">The requested recording frame rate.</param>
    public LinuxUsbVideoCamera(
        string devicePath = DefaultDevicePath,
        int width = DefaultWidth,
        int height = DefaultHeight,
        int framesPerSecond = DefaultFramesPerSecond)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
        {
            throw new ArgumentException("Camera device path must not be empty.", nameof(devicePath));
        }

        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "Camera width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "Camera height must be positive.");
        }

        if (framesPerSecond <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(framesPerSecond),
                framesPerSecond,
                "Camera frames per second must be positive.");
        }

        _devicePath = devicePath;
        _requestedWidth = width;
        _requestedHeight = height;
        _requestedFramesPerSecond = framesPerSecond;
    }

    /// <summary>
    /// Gets the Linux V4L2 capture device path used by this camera.
    /// </summary>
    public string DevicePath => _devicePath;

    /// <summary>
    /// Gets the requested capture width in pixels.
    /// </summary>
    public int RequestedWidth => _requestedWidth;

    /// <summary>
    /// Gets the requested capture height in pixels.
    /// </summary>
    public int RequestedHeight => _requestedHeight;

    /// <summary>
    /// Gets the requested recording frame rate.
    /// </summary>
    public int RequestedFramesPerSecond => _requestedFramesPerSecond;

    /// <summary>
    /// Gets the width of the most recently recorded video after driver negotiation.
    /// </summary>
    public int LastRecordingWidth { get; private set; }

    /// <summary>
    /// Gets the height of the most recently recorded video after driver negotiation.
    /// </summary>
    public int LastRecordingHeight { get; private set; }

    /// <summary>
    /// Gets the negotiated V4L2 pixel format fourcc of the most recently recorded video.
    /// </summary>
    public string LastRecordingPixelFormat { get; private set; } = string.Empty;

    /// <summary>
    /// Gets the number of frames in the most recently completed recording.
    /// </summary>
    public int LastRecordingFrameCount { get; private set; }

    /// <summary>
    /// Gets the negotiated frame rate of the most recently completed recording.
    /// </summary>
    public double LastRecordingFramesPerSecond { get; private set; }

    /// <summary>
    /// Gets the playback duration of the most recently completed recording.
    /// </summary>
    public TimeSpan LastRecordingDuration { get; private set; }

    /// <summary>
    /// Gets the AVI file size in bytes of the most recently completed recording.
    /// </summary>
    public long LastRecordingBytes { get; private set; }

    /// <summary>
    /// Records a Motion JPEG AVI video for the requested duration.
    /// </summary>
    /// <param name="outputPath">The AVI file path to create or overwrite.</param>
    /// <param name="duration">The requested video duration.</param>
    /// <param name="cancellationToken">A token used to cancel capture and finalize a partial AVI.</param>
    /// <returns>Details of the completed recording.</returns>
    public Task<LinuxUsbVideoRecording> RecordVideoAsync(
        string outputPath,
        TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("Video output path must not be empty.", nameof(outputPath));
        }

        if (duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "Video duration must be positive.");
        }

        var fullOutputPath = Path.GetFullPath(outputPath);
        return Task.Run(
            () => RecordVideoCore(fullOutputPath, duration, cancellationToken),
            cancellationToken);
    }

    internal static int CalculateFrameCount(TimeSpan duration, uint frameRateScale, uint frameRateRate)
    {
        if (duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "Video duration must be positive.");
        }

        if (frameRateScale == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameRateScale), frameRateScale, "Frame rate scale must be positive.");
        }

        if (frameRateRate == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameRateRate), frameRateRate, "Frame rate rate must be positive.");
        }

        var frameCount = Math.Ceiling(duration.TotalSeconds * frameRateRate / frameRateScale);
        if (!double.IsFinite(frameCount) || frameCount > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(duration),
                duration,
                "Video duration is too long for a single recording.");
        }

        return Math.Max(1, (int)frameCount);
    }

    internal static TimeSpan CalculatePlaybackDuration(int frameCount, uint frameRateScale, uint frameRateRate)
    {
        if (frameCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameCount), frameCount, "Frame count must not be negative.");
        }

        if (frameRateScale == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameRateScale), frameRateScale, "Frame rate scale must be positive.");
        }

        if (frameRateRate == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameRateRate), frameRateRate, "Frame rate rate must be positive.");
        }

        if (frameCount == 0)
        {
            return TimeSpan.Zero;
        }

        var seconds = frameCount * (double)frameRateScale / frameRateRate;
        if (!double.IsFinite(seconds) || seconds > TimeSpan.MaxValue.TotalSeconds)
        {
            throw new ArgumentOutOfRangeException(nameof(frameCount), frameCount, "Playback duration is too long.");
        }

        return TimeSpan.FromSeconds(seconds);
    }

    private LinuxUsbVideoRecording RecordVideoCore(
        string outputPath,
        TimeSpan duration,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var stream = UsbV4l2JpegStream.Open(
            _devicePath,
            _requestedWidth,
            _requestedHeight,
            _requestedFramesPerSecond);

        var targetFrameCount = CalculateFrameCount(duration, stream.FrameRateScale, stream.FrameRateRate);

        var outputDirectory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        var recordedFrameCount = 0;
        long fileBytes;

        using (var file = new FileStream(outputPath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read))
        {
            using (var writer = new MjpegAviWriter(
                file,
                stream.Width,
                stream.Height,
                stream.FrameRateScale,
                stream.FrameRateRate))
            {
                for (var i = 0; i < targetFrameCount; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var frame = stream.ReadFrame(FrameTimeout, cancellationToken);
                    writer.WriteFrame(frame);
                    recordedFrameCount++;
                }

                writer.Finish();
            }

            file.Flush();
            fileBytes = file.Length;
        }

        var playbackDuration = CalculatePlaybackDuration(
            recordedFrameCount,
            stream.FrameRateScale,
            stream.FrameRateRate);

        LastRecordingWidth = stream.Width;
        LastRecordingHeight = stream.Height;
        LastRecordingPixelFormat = stream.PixelFormat;
        LastRecordingFrameCount = recordedFrameCount;
        LastRecordingFramesPerSecond = stream.FramesPerSecond;
        LastRecordingDuration = playbackDuration;
        LastRecordingBytes = fileBytes;

        return new LinuxUsbVideoRecording(
            outputPath,
            stream.Width,
            stream.Height,
            stream.PixelFormat,
            recordedFrameCount,
            stream.FramesPerSecond,
            playbackDuration,
            fileBytes);
    }
}
