using Meadow;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace M4L.Unit.Tests;

public class LinuxUsbVideoCameraTests
{
    [Fact]
    public void Constructor_UsesExpectedDefaults()
    {
        var camera = new LinuxUsbVideoCamera();

        Assert.Equal("/dev/video0", camera.DevicePath);
        Assert.Equal(1280, camera.RequestedWidth);
        Assert.Equal(720, camera.RequestedHeight);
        Assert.Equal(30, camera.RequestedFramesPerSecond);
        Assert.Equal(0, camera.LastRecordingWidth);
        Assert.Equal(0, camera.LastRecordingHeight);
        Assert.Equal(string.Empty, camera.LastRecordingPixelFormat);
        Assert.Equal(0, camera.LastRecordingFrameCount);
        Assert.Equal(0, camera.LastRecordingFramesPerSecond);
        Assert.Equal(TimeSpan.Zero, camera.LastRecordingDuration);
        Assert.Equal(0, camera.LastRecordingBytes);
    }

    [Fact]
    public void Constructor_AcceptsCustomDeviceAndSettings()
    {
        var camera = new LinuxUsbVideoCamera("/dev/video2", 640, 480, 15);

        Assert.Equal("/dev/video2", camera.DevicePath);
        Assert.Equal(640, camera.RequestedWidth);
        Assert.Equal(480, camera.RequestedHeight);
        Assert.Equal(15, camera.RequestedFramesPerSecond);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_RejectsEmptyDevicePath(string? devicePath)
    {
        var exception = Assert.Throws<ArgumentException>(() => new LinuxUsbVideoCamera(devicePath!));

        Assert.Equal("devicePath", exception.ParamName);
        Assert.Contains("must not be empty", exception.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-1280)]
    public void Constructor_RejectsNonPositiveWidth(int width)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => new LinuxUsbVideoCamera(LinuxUsbVideoCamera.DefaultDevicePath, width, 720));

        Assert.Equal("width", exception.ParamName);
        Assert.Contains("must be positive", exception.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-720)]
    public void Constructor_RejectsNonPositiveHeight(int height)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => new LinuxUsbVideoCamera(LinuxUsbVideoCamera.DefaultDevicePath, 1280, height));

        Assert.Equal("height", exception.ParamName);
        Assert.Contains("must be positive", exception.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-30)]
    public void Constructor_RejectsNonPositiveFramesPerSecond(int framesPerSecond)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => new LinuxUsbVideoCamera(LinuxUsbVideoCamera.DefaultDevicePath, 1280, 720, framesPerSecond));

        Assert.Equal("framesPerSecond", exception.ParamName);
        Assert.Contains("must be positive", exception.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RecordVideoAsync_RejectsEmptyOutputPath(string? outputPath)
    {
        var camera = new LinuxUsbVideoCamera();

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => camera.RecordVideoAsync(outputPath!, TimeSpan.FromSeconds(1)));

        Assert.Equal("outputPath", exception.ParamName);
        Assert.Contains("must not be empty", exception.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task RecordVideoAsync_RejectsNonPositiveDuration(int seconds)
    {
        var camera = new LinuxUsbVideoCamera();

        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => camera.RecordVideoAsync("capture.avi", TimeSpan.FromSeconds(seconds)));

        Assert.Equal("duration", exception.ParamName);
        Assert.Contains("must be positive", exception.Message);
    }

    [Fact]
    public async Task RecordVideoAsync_RejectsCanceledTokenBeforeHardwareAccess()
    {
        var camera = new LinuxUsbVideoCamera();
        using var cancellation = new System.Threading.CancellationTokenSource();
        cancellation.Cancel();

        var task = camera.RecordVideoAsync("capture.avi", TimeSpan.FromSeconds(1), cancellation.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Theory]
    [InlineData(3.0, 1u, 30u, 90)]
    [InlineData(1.5, 1001u, 30000u, 45)]
    [InlineData(0.01, 1u, 30u, 1)]
    [InlineData(1.0, 1u, 25u, 25)]
    public void CalculateFrameCount_UsesRationalFrameRate(
        double durationSeconds,
        uint scale,
        uint rate,
        int expected)
    {
        var result = LinuxUsbVideoCamera.CalculateFrameCount(TimeSpan.FromSeconds(durationSeconds), scale, rate);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(1, 1u, 30u, 0.0333333)]
    [InlineData(45, 1001u, 30000u, 1.5015)]
    [InlineData(0, 1u, 30u, 0)]
    public void CalculatePlaybackDuration_UsesRationalFrameRate(
        int frameCount,
        uint scale,
        uint rate,
        double expectedSeconds)
    {
        var result = LinuxUsbVideoCamera.CalculatePlaybackDuration(frameCount, scale, rate);

        Assert.InRange(result.TotalSeconds, expectedSeconds - 0.00001, expectedSeconds + 0.00001);
    }

    [Fact]
    public void MjpegAviWriter_WritesValidHeaderFramesAndIndex()
    {
        var firstFrame = new byte[] { 0xFF, 0xD8, 0x11, 0xFF, 0xD9 };
        var secondFrame = new byte[] { 0xFF, 0xD8, 0x22, 0x33, 0xFF, 0xD9 };
        using var stream = new MemoryStream();

        using (var writer = new MjpegAviWriter(stream, 640, 480, 1, 30))
        {
            writer.WriteFrame(firstFrame);
            writer.WriteFrame(secondFrame);
            writer.Finish();
            writer.Finish();

            var exception = Assert.Throws<InvalidOperationException>(() => writer.WriteFrame(firstFrame));
            Assert.Contains("finished", exception.Message, StringComparison.OrdinalIgnoreCase);
        }

        var bytes = stream.ToArray();

        Assert.Equal(292, bytes.Length);
        Assert.Equal("RIFF", Ascii(bytes, 0, 4));
        Assert.Equal((uint)(bytes.Length - 8), ReadUInt32(bytes, 4));
        Assert.Equal("AVI ", Ascii(bytes, 8, 4));
        Assert.Equal("LIST", Ascii(bytes, 12, 4));
        Assert.Equal(192u, ReadUInt32(bytes, 16));
        Assert.Equal("hdrl", Ascii(bytes, 20, 4));
        Assert.Equal("avih", Ascii(bytes, 24, 4));
        Assert.Equal(56u, ReadUInt32(bytes, 28));
        Assert.Equal(33333u, ReadUInt32(bytes, 32));
        Assert.Equal(2u, ReadUInt32(bytes, 48));
        Assert.Equal(1u, ReadUInt32(bytes, 56));
        Assert.Equal(6u, ReadUInt32(bytes, 60));
        Assert.Equal(640u, ReadUInt32(bytes, 64));
        Assert.Equal(480u, ReadUInt32(bytes, 68));
        Assert.Equal("LIST", Ascii(bytes, 88, 4));
        Assert.Equal(116u, ReadUInt32(bytes, 92));
        Assert.Equal("strl", Ascii(bytes, 96, 4));
        Assert.Equal("strh", Ascii(bytes, 100, 4));
        Assert.Equal("vids", Ascii(bytes, 108, 4));
        Assert.Equal("MJPG", Ascii(bytes, 112, 4));
        Assert.Equal(1u, ReadUInt32(bytes, 128));
        Assert.Equal(30u, ReadUInt32(bytes, 132));
        Assert.Equal(2u, ReadUInt32(bytes, 140));
        Assert.Equal(6u, ReadUInt32(bytes, 144));
        Assert.Equal("strf", Ascii(bytes, 164, 4));
        Assert.Equal(40u, ReadUInt32(bytes, 168));
        Assert.Equal(40u, ReadUInt32(bytes, 172));
        Assert.Equal(640u, ReadUInt32(bytes, 176));
        Assert.Equal(480u, ReadUInt32(bytes, 180));
        Assert.Equal((ushort)1, ReadUInt16(bytes, 184));
        Assert.Equal((ushort)24, ReadUInt16(bytes, 186));
        Assert.Equal("MJPG", Ascii(bytes, 188, 4));

        Assert.Equal("LIST", Ascii(bytes, 212, 4));
        Assert.Equal(32u, ReadUInt32(bytes, 216));
        Assert.Equal("movi", Ascii(bytes, 220, 4));
        Assert.Equal("00dc", Ascii(bytes, 224, 4));
        Assert.Equal((uint)firstFrame.Length, ReadUInt32(bytes, 228));
        Assert.Equal(firstFrame, bytes.AsSpan(232, firstFrame.Length).ToArray());
        Assert.Equal((byte)0, bytes[237]);
        Assert.Equal("00dc", Ascii(bytes, 238, 4));
        Assert.Equal((uint)secondFrame.Length, ReadUInt32(bytes, 242));
        Assert.Equal(secondFrame, bytes.AsSpan(246, secondFrame.Length).ToArray());

        Assert.Equal("idx1", Ascii(bytes, 252, 4));
        Assert.Equal(32u, ReadUInt32(bytes, 256));
        Assert.Equal("00dc", Ascii(bytes, 260, 4));
        Assert.Equal(0x10u, ReadUInt32(bytes, 264));
        Assert.Equal(4u, ReadUInt32(bytes, 268));
        Assert.Equal((uint)firstFrame.Length, ReadUInt32(bytes, 272));
        Assert.Equal("00dc", Ascii(bytes, 276, 4));
        Assert.Equal(0x10u, ReadUInt32(bytes, 280));
        Assert.Equal(18u, ReadUInt32(bytes, 284));
        Assert.Equal((uint)secondFrame.Length, ReadUInt32(bytes, 288));
    }

    [Fact]
    public void MjpegAviWriter_DisposeFinalizesPartialRecording()
    {
        var frame = new byte[] { 0xFF, 0xD8, 0x01, 0x02, 0xFF, 0xD9 };
        using var stream = new MemoryStream();

        using (var writer = new MjpegAviWriter(stream, 320, 240, 1, 30))
        {
            writer.WriteFrame(frame);
        }

        var bytes = stream.ToArray();

        Assert.Equal("RIFF", Ascii(bytes, 0, 4));
        Assert.Equal((uint)(bytes.Length - 8), ReadUInt32(bytes, 4));
        Assert.Equal(1u, ReadUInt32(bytes, 48));
        Assert.Equal("idx1", Ascii(bytes, bytes.Length - 24, 4));
        Assert.Equal(16u, ReadUInt32(bytes, bytes.Length - 20));
        Assert.Equal((uint)frame.Length, ReadUInt32(bytes, bytes.Length - 4));
    }

    [Fact]
    public void MjpegAviWriter_RejectsNullOrEmptyFrame()
    {
        using var stream = new MemoryStream();
        using var writer = new MjpegAviWriter(stream, 320, 240, 1, 30);

        Assert.Throws<ArgumentNullException>(() => writer.WriteFrame(null!));
        var exception = Assert.Throws<ArgumentException>(() => writer.WriteFrame(Array.Empty<byte>()));
        Assert.Equal("frame", exception.ParamName);
    }

    [Fact]
    public void MjpegAviWriter_RejectsNonWritableOrNonSeekableStream()
    {
        using var readOnly = new MemoryStream(new byte[16], writable: false);
        var writableException = Assert.Throws<ArgumentException>(
            () => new MjpegAviWriter(readOnly, 320, 240, 1, 30));
        Assert.Equal("stream", writableException.ParamName);

        using var nonSeekable = new NonSeekableWriteStream();
        var seekException = Assert.Throws<ArgumentException>(
            () => new MjpegAviWriter(nonSeekable, 320, 240, 1, 30));
        Assert.Equal("stream", seekException.ParamName);
    }

    [Theory]
    [InlineData(0, 240, 1u, 30u)]
    [InlineData(32768, 240, 1u, 30u)]
    [InlineData(320, 0, 1u, 30u)]
    [InlineData(320, 32768, 1u, 30u)]
    [InlineData(320, 240, 0u, 30u)]
    [InlineData(320, 240, 1u, 0u)]
    public void MjpegAviWriter_RejectsInvalidDimensionsAndFrameRate(
        int width,
        int height,
        uint scale,
        uint rate)
    {
        using var stream = new MemoryStream();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => new MjpegAviWriter(stream, width, height, scale, rate));
    }

    private static string Ascii(byte[] data, int offset, int length)
    {
        return Encoding.ASCII.GetString(data, offset, length);
    }

    private static uint ReadUInt32(byte[] data, int offset)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));
    }

    private static ushort ReadUInt16(byte[] data, int offset)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset, 2));
    }

    private sealed class NonSeekableWriteStream : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
        }
    }
}
