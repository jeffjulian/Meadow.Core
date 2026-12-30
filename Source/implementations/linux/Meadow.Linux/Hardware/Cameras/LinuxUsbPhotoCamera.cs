using Meadow.Peripherals.Sensors.Cameras;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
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

    private const string LibC = "libc";
    private const int OpenReadWrite = 0x0002;
    private const int OpenNonBlock = 0x0800;
    private const int OpenCloseOnExec = 0x80000;
    private const int ProtRead = 0x1;
    private const int ProtWrite = 0x2;
    private const int MapShared = 0x1;

    private const int V4l2CapVideoCapture = 0x00000001;
    private const int V4l2CapStreaming = 0x04000000;
    private const uint V4l2CapDeviceCaps = 0x80000000;
    private const uint V4l2BufTypeVideoCapture = 1;
    private const uint V4l2MemoryMmap = 1;
    private const uint V4l2FieldAny = 0;
    private const uint V4l2PixelFormatMpeg = 0x47504A4D; // 'M','J','P','G'
    private const uint V4l2PixelFormatJpeg = 0x4750454A; // 'J','P','E','G'

    private const int VidiocQueryCap = unchecked((int)0x80685600);
    private const int VidiocEnumFmt = unchecked((int)0xC0405602);
    private const int VidiocSetFormat = unchecked((int)0xC0D05605);
    private const int VidiocRequestBuffers = unchecked((int)0xC0145608);
    private const int VidiocQueryBuffer = unchecked((int)0xC0585609);
    private const int VidiocQueueBuffer = unchecked((int)0xC058560F);
    private const int VidiocDequeueBuffer = unchecked((int)0xC0585611);
    private const int VidiocStreamOn = unchecked((int)0x40045612);
    private const int VidiocStreamOff = unchecked((int)0x40045613);

    private const short PollIn = 0x0001;
    private const short PollError = 0x0008;
    private const short PollHangUp = 0x0010;
    private const short PollInvalid = 0x0020;

    private const int ErrorInterrupted = 4;
    private const int ErrorAgain = 11;
    private const int ErrorInvalid = 22;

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

    private unsafe byte[] CapturePhotoCore()
    {
        var fd = OpenDevice(_devicePath);
        try
        {
            QueryCapabilities(fd);

            var pixelFormat = SelectJpegFormat(fd);
            SetCaptureFormat(fd, pixelFormat);

            var bufferCount = RequestBuffers(fd, 4);
            var buffers = new List<(IntPtr Address, uint Length)>(checked((int)bufferCount));
            var streaming = false;

            try
            {
                for (uint index = 0; index < bufferCount; index++)
                {
                    var mapped = MapAndQueueBuffer(fd, index);
                    buffers.Add(mapped);
                }

                var streamOn = 1;
                if (Native.ioctl(fd, VidiocStreamOn, &streamOn) < 0)
                {
                    throw CreateIoctlException(fd, "VIDIOC_STREAMON");
                }

                streaming = true;

                var jpeg = WaitForFrame(fd, buffers);
                LastCaptureBytes = jpeg.Length;
                return jpeg;
            }
            finally
            {
                if (streaming)
                {
                    var streamOff = 0;
                    _ = Native.ioctl(fd, VidiocStreamOff, &streamOff);
                }

                for (var i = buffers.Count - 1; i >= 0; i--)
                {
                    var buffer = buffers[i];
                    if (buffer.Address != IntPtr.Zero)
                    {
                        _ = Native.munmap(buffer.Address, buffer.Length);
                    }
                }
            }

            void SetCaptureFormat(int fileDescriptor, uint format)
            {
                var v4l2Format = default(V4l2Format);
                v4l2Format.Type = V4l2BufTypeVideoCapture;
                v4l2Format.Pix.Width = (uint)_requestedWidth;
                v4l2Format.Pix.Height = (uint)_requestedHeight;
                v4l2Format.Pix.PixelFormat = format;
                v4l2Format.Pix.Field = V4l2FieldAny;

                if (Native.ioctl(fileDescriptor, VidiocSetFormat, &v4l2Format) < 0)
                {
                    throw CreateIoctlException(fileDescriptor, "VIDIOC_S_FMT");
                }

                if (v4l2Format.Pix.PixelFormat != V4l2PixelFormatMpeg
                    && v4l2Format.Pix.PixelFormat != V4l2PixelFormatJpeg)
                {
                    throw new NotSupportedException(
                        $"The camera at '{_devicePath}' negotiated pixel format " +
                        $"'{FormatFourCc(v4l2Format.Pix.PixelFormat)}' instead of MJPEG/JPEG. " +
                        "Only V4L2 MJPEG/JPEG capture is supported.");
                }

                LastCaptureWidth = checked((int)v4l2Format.Pix.Width);
                LastCaptureHeight = checked((int)v4l2Format.Pix.Height);
                LastCapturePixelFormat = FormatFourCc(v4l2Format.Pix.PixelFormat);
            }
        }
        finally
        {
            _ = Native.close(fd);
        }
    }

    private static unsafe uint RequestBuffers(int fd, uint count)
    {
        var request = default(V4l2RequestBuffers);
        request.Count = count;
        request.Type = V4l2BufTypeVideoCapture;
        request.Memory = V4l2MemoryMmap;

        if (Native.ioctl(fd, VidiocRequestBuffers, &request) < 0)
        {
            throw CreateIoctlException(fd, "VIDIOC_REQBUFS");
        }

        if (request.Count == 0)
        {
            throw new IOException("V4L2 VIDIOC_REQBUFS returned zero buffers for the USB camera.");
        }

        return request.Count;
    }

    private static unsafe (IntPtr Address, uint Length) MapAndQueueBuffer(int fd, uint index)
    {
        var query = default(V4l2Buffer);
        query.Index = index;
        query.Type = V4l2BufTypeVideoCapture;
        query.Memory = V4l2MemoryMmap;

        if (Native.ioctl(fd, VidiocQueryBuffer, &query) < 0)
        {
            throw CreateIoctlException(fd, "VIDIOC_QUERYBUF");
        }

        if (query.Length == 0)
        {
            throw new IOException($"V4L2 buffer {index} reported a zero length while querying the device.");
        }

        var address = Native.mmap(
            IntPtr.Zero,
            query.Length,
            ProtRead | ProtWrite,
            MapShared,
            fd,
            query.Offset);

        if (address == new IntPtr(-1))
        {
            var errno = Marshal.GetLastWin32Error();
            throw new IOException(
                $"mmap failed for V4L2 buffer {index} on device (errno {errno}: {DescribeErrno(errno)}).");
        }

        var queue = default(V4l2Buffer);
        queue.Index = index;
        queue.Type = V4l2BufTypeVideoCapture;
        queue.Memory = V4l2MemoryMmap;

        if (Native.ioctl(fd, VidiocQueueBuffer, &queue) < 0)
        {
            var errno = Marshal.GetLastWin32Error();
            _ = Native.munmap(address, query.Length);
            throw new IOException(
                $"VIDIOC_QBUF failed for V4L2 buffer {index} (errno {errno}: {DescribeErrno(errno)}).");
        }

        return (address, query.Length);
    }

    private static unsafe byte[] WaitForFrame(int fd, List<(IntPtr Address, uint Length)> buffers)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (true)
        {
            var remaining = deadline - DateTime.UtcNow;
            var timeoutMs = remaining > TimeSpan.Zero
                ? checked((int)Math.Min(remaining.TotalMilliseconds, int.MaxValue))
                : 0;

            var pollFd = new PollFd
            {
                Fd = fd,
                Events = PollIn
            };

            var pollResult = Native.poll(ref pollFd, 1, timeoutMs);
            if (pollResult < 0)
            {
                var errno = Marshal.GetLastWin32Error();
                if (errno == ErrorInterrupted)
                {
                    continue;
                }

                throw new IOException(
                    $"poll failed while waiting for a camera frame (errno {errno}: {DescribeErrno(errno)}).");
            }

            if (pollResult == 0)
            {
                throw new TimeoutException("Timed out waiting for a frame from the USB camera.");
            }

            if ((pollFd.Revents & (PollError | PollHangUp | PollInvalid)) != 0)
            {
                throw new IOException(
                    $"The USB camera reported a poll error (revents 0x{pollFd.Revents:X4}).");
            }

            if ((pollFd.Revents & PollIn) == 0)
            {
                continue;
            }

            var dequeue = default(V4l2Buffer);
            dequeue.Type = V4l2BufTypeVideoCapture;
            dequeue.Memory = V4l2MemoryMmap;

            if (Native.ioctl(fd, VidiocDequeueBuffer, &dequeue) < 0)
            {
                var errno = Marshal.GetLastWin32Error();
                if (errno == ErrorAgain || errno == ErrorInterrupted)
                {
                    continue;
                }

                throw new IOException(
                    $"VIDIOC_DQBUF failed while dequeuing a camera frame (errno {errno}: {DescribeErrno(errno)}).");
            }

            if (dequeue.Index >= buffers.Count)
            {
                throw new IOException(
                    $"VIDIOC_DQBUF returned buffer index {dequeue.Index}, but only {buffers.Count} buffers were mapped.");
            }

            var buffer = buffers[checked((int)dequeue.Index)];
            if (dequeue.BytesUsed == 0)
            {
                continue;
            }

            if (dequeue.BytesUsed > buffer.Length)
            {
                throw new IOException(
                    $"VIDIOC_DQBUF reported {dequeue.BytesUsed} bytes for buffer {dequeue.Index}, " +
                    $"which exceeds the mapped length {buffer.Length}.");
            }

            var raw = new byte[dequeue.BytesUsed];
            Marshal.Copy(buffer.Address, raw, 0, raw.Length);
            return ExtractJpegPayload(raw);
        }
    }

    private static unsafe void QueryCapabilities(int fd)
    {
        var capability = default(V4l2Capability);
        if (Native.ioctl(fd, VidiocQueryCap, &capability) < 0)
        {
            throw CreateIoctlException(fd, "VIDIOC_QUERYCAP");
        }

        var effectiveCapabilities = (capability.Capabilities & V4l2CapDeviceCaps) != 0
            ? capability.DeviceCaps
            : capability.Capabilities;

        if ((effectiveCapabilities & V4l2CapVideoCapture) == 0)
        {
            throw new NotSupportedException(
                $"The V4L2 device is not a video capture device (capabilities 0x{effectiveCapabilities:X8}).");
        }

        if ((effectiveCapabilities & V4l2CapStreaming) == 0)
        {
            throw new NotSupportedException(
                "The USB camera does not support V4L2 streaming I/O (V4L2_CAP_STREAMING).");
        }
    }

    private static unsafe uint SelectJpegFormat(int fd)
    {
        var supported = new List<string>();
        for (uint index = 0; ; index++)
        {
            var description = default(V4l2Fmtdesc);
            description.Index = index;
            description.Type = V4l2BufTypeVideoCapture;

            if (Native.ioctl(fd, VidiocEnumFmt, &description) < 0)
            {
                var errno = Marshal.GetLastWin32Error();
                if (errno == ErrorInvalid)
                {
                    break;
                }

                throw CreateIoctlException(fd, "VIDIOC_ENUM_FMT");
            }

            var fourCc = FormatFourCc(description.PixelFormat);
            supported.Add(fourCc);
            if (description.PixelFormat == V4l2PixelFormatMpeg
                || description.PixelFormat == V4l2PixelFormatJpeg)
            {
                return description.PixelFormat;
            }
        }

        var formats = supported.Count == 0 ? "<none>" : string.Join(", ", supported);
        throw new NotSupportedException(
            "The USB camera does not expose a V4L2 MJPEG or JPEG capture format. " +
            $"Supported formats: {formats}.");
    }

    private static int OpenDevice(string devicePath)
    {
        var fd = Native.open(devicePath, OpenReadWrite | OpenNonBlock | OpenCloseOnExec);
        if (fd >= 0)
        {
            return fd;
        }

        var errno = Marshal.GetLastWin32Error();
        switch (errno)
        {
            case 2:
                throw new FileNotFoundException(
                    $"USB camera device '{devicePath}' was not found. Ensure the UVC camera is connected and " +
                    "the device node is passed into the container (for example --device /dev/video0:/dev/video0:rwm).",
                    devicePath);
            case 1:
            case 13:
                throw new UnauthorizedAccessException(
                    $"Permission denied opening USB camera device '{devicePath}' (errno {errno}). " +
                    "Add the process user to the 'video' group or run with access to the V4L2 device node.");
            case 16:
                throw new IOException(
                    $"USB camera device '{devicePath}' is busy (errno {errno}). Another process may be streaming from it.");
            default:
                throw new IOException(
                    $"Unable to open USB camera device '{devicePath}' (errno {errno}: {DescribeErrno(errno)}).");
        }
    }

    private static IOException CreateIoctlException(int fd, string operation)
    {
        var errno = Marshal.GetLastWin32Error();
        return new IOException(
            $"V4L2 {operation} failed on file descriptor {fd} (errno {errno}: {DescribeErrno(errno)}).");
    }

    internal static byte[] ExtractJpegPayload(byte[] frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (frame.Length < 4)
        {
            throw new InvalidDataException(
                $"V4L2 frame is too small to contain a JPEG image ({frame.Length} bytes).");
        }

        if (frame[0] != 0xFF || frame[1] != 0xD8)
        {
            throw new InvalidDataException(
                $"V4L2 MJPEG frame does not start with a JPEG SOI marker (first bytes: {frame[0]:X2} {frame[1]:X2}).");
        }

        var end = -1;
        for (var i = 2; i < frame.Length - 1; i++)
        {
            if (frame[i] == 0xFF && frame[i + 1] == 0xD9)
            {
                end = i + 1;
                break;
            }
        }

        if (end < 0)
        {
            throw new InvalidDataException(
                $"V4L2 MJPEG frame does not contain a JPEG EOI marker ({frame.Length} bytes).");
        }

        if (end == frame.Length - 1)
        {
            return frame;
        }

        var jpeg = new byte[end + 1];
        Buffer.BlockCopy(frame, 0, jpeg, 0, jpeg.Length);
        return jpeg;
    }

    private static string FormatFourCc(uint fourCc)
    {
        var chars = new char[4];
        for (var i = 0; i < 4; i++)
        {
            var value = (byte)(fourCc >> (8 * i));
            chars[i] = value >= 0x20 && value < 0x7F ? (char)value : '?';
        }

        return new string(chars);
    }

    private static string DescribeErrno(int errno)
    {
        return errno switch
        {
            1 => "Operation not permitted",
            2 => "No such file or directory",
            4 => "Interrupted system call",
            6 => "No such device or address",
            9 => "Bad file descriptor",
            11 => "Resource temporarily unavailable",
            12 => "Out of memory",
            13 => "Permission denied",
            16 => "Device or resource busy",
            19 => "No such device",
            22 => "Invalid argument",
            25 => "Inappropriate ioctl for device",
            _ => "See Linux errno documentation"
        };
    }

    private static unsafe class Native
    {
        [DllImport(LibC, SetLastError = true)]
        public static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string pathname, int flags);

        [DllImport(LibC, SetLastError = true)]
        public static extern int close(int handle);

        [DllImport(LibC, SetLastError = true)]
        public static extern int ioctl(int fd, int request, void* arg);

        [DllImport(LibC, SetLastError = true)]
        public static extern IntPtr mmap(
            IntPtr address,
            nuint length,
            int protection,
            int flags,
            int fd,
            long offset);

        [DllImport(LibC, SetLastError = true)]
        public static extern int munmap(IntPtr address, nuint length);

        [DllImport(LibC, SetLastError = true)]
        public static extern int poll(ref PollFd fds, nuint nfds, int timeout);
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct V4l2Capability
    {
        public fixed byte Driver[16];
        public fixed byte Card[32];
        public fixed byte BusInfo[32];
        public uint Version;
        public uint Capabilities;
        public uint DeviceCaps;
        public fixed uint Reserved[3];
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct V4l2Fmtdesc
    {
        public uint Index;
        public uint Type;
        public uint Flags;
        public fixed byte Description[32];
        public uint PixelFormat;
        public uint MbusCode;
        public fixed uint Reserved[3];
    }

    [StructLayout(LayoutKind.Explicit, Size = 208)]
    private struct V4l2Format
    {
        [FieldOffset(0)]
        public uint Type;

        [FieldOffset(8)]
        public V4l2PixFormat Pix;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct V4l2PixFormat
    {
        public uint Width;
        public uint Height;
        public uint PixelFormat;
        public uint Field;
        public uint BytesPerLine;
        public uint SizeImage;
        public uint Colorspace;
        public uint Priv;
        public uint Flags;
        public uint YcbcrEnc;
        public uint Quantization;
        public uint XferFunc;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct V4l2RequestBuffers
    {
        public uint Count;
        public uint Type;
        public uint Memory;
        public uint Capabilities;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Explicit, Size = 88)]
    private struct V4l2Buffer
    {
        [FieldOffset(0)]
        public uint Index;

        [FieldOffset(4)]
        public uint Type;

        [FieldOffset(8)]
        public uint BytesUsed;

        [FieldOffset(12)]
        public uint Flags;

        [FieldOffset(16)]
        public uint Field;

        [FieldOffset(56)]
        public uint Sequence;

        [FieldOffset(60)]
        public uint Memory;

        [FieldOffset(64)]
        public uint Offset;

        [FieldOffset(72)]
        public uint Length;

        [FieldOffset(76)]
        public uint Reserved2;

        [FieldOffset(80)]
        public int RequestFd;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PollFd
    {
        public int Fd;
        public short Events;
        public short Revents;
    }
}
