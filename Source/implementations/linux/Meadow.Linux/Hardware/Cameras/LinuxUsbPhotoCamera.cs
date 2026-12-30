using Meadow.Peripherals.Sensors.Cameras;
using System;
using System.Threading.Tasks;

namespace Meadow;

/// <summary>
/// Captures still JPEG photos from a USB Video Class (UVC) camera using the Linux V4L2 streaming API.
/// </summary>
/// <remarks>
/// <para>
/// This camera implementation uses the Linux MPU's V4L2 device node (for example <c>/dev/video0</c>)
/// directly through libc ioctls and does not use the MCU companion sketch, Arduino Bridge, or any local
/// GPIO/SPI/I2C fallback.
/// </para>
/// <para>
/// The camera must expose an MJPEG or JPEG V4L2 capture format. MJPEG frames are captured as-is and returned
/// as JPEG bytes; the camera's native JPEG payload is not re-encoded. Unsupported formats, missing devices,
/// permission failures, and capture timeouts produce explicit exceptions.
/// </para>
/// </remarks>
public sealed class LinuxUsbPhotoCamera : IPhotoCamera
{
    /// <summary>
    /// The default Linux V4L2 capture device path.
    /// </summary>
    public const string DefaultDevicePath = "/dev/video0";

    /// <summary>
    /// The default requested capture width in pixels.
    /// </summary>
    public const int DefaultWidth = 1280;

    /// <summary>
    /// The default requested capture height in pixels.
    /// </summary>
    public const int DefaultHeight = 720;

    private readonly string _devicePath;
    private readonly int _requestedWidth;
    private readonly int _requestedHeight;

    /// <summary>
    /// Initializes a new instance of the <see cref="LinuxUsbPhotoCamera"/> class.
    /// </summary>
    /// <param name="devicePath">The Linux V4L2 capture device path.</param>
    /// <param name="width">The requested capture width in pixels.</param>
    /// <param name="height">The requested capture height in pixels.</param>
    public LinuxUsbPhotoCamera(
        string devicePath = DefaultDevicePath,
        int width = DefaultWidth,
        int height = DefaultHeight)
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

        _devicePath = devicePath;
        _requestedWidth = width;
        _requestedHeight = height;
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
    /// Gets the width of the most recently captured frame after driver negotiation.
    /// </summary>
    public int LastCaptureWidth { get; private set; }

    /// <summary>
    /// Gets the height of the most recently captured frame after driver negotiation.
    /// </summary>
    public int LastCaptureHeight { get; private set; }

    /// <summary>
    /// Gets the negotiated V4L2 pixel format fourcc of the most recently captured frame.
    /// </summary>
    public string LastCapturePixelFormat { get; private set; } = string.Empty;

    /// <summary>
    /// Gets the number of bytes in the most recently captured JPEG payload.
    /// </summary>
    public int LastCaptureBytes { get; private set; }

    /// <inheritdoc/>
    public Task<byte[]> CapturePhoto()
    {
        return Task.FromResult(CapturePhotoCore());
    }

    private byte[] CapturePhotoCore()
    {
        using var stream = UsbV4l2JpegStream.Open(_devicePath, _requestedWidth, _requestedHeight);
        var jpeg = stream.ReadFrame(TimeSpan.FromSeconds(10));
        LastCaptureWidth = stream.Width;
        LastCaptureHeight = stream.Height;
        LastCapturePixelFormat = stream.PixelFormat;
        LastCaptureBytes = jpeg.Length;
        return jpeg;
    }

    internal static byte[] ExtractJpegPayload(byte[] frame)
    {
        return UsbV4l2JpegStream.ExtractJpegPayload(frame);
    }
}
