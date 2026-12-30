using Meadow;
using System;
using System.IO;
using Xunit;

namespace M4L.Unit.Tests;

public class LinuxUsbPhotoCameraTests
{
    [Fact]
    public void Constructor_UsesExpectedDefaults()
    {
        var camera = new LinuxUsbPhotoCamera();

        Assert.Equal("/dev/video0", camera.DevicePath);
        Assert.Equal(1280, camera.RequestedWidth);
        Assert.Equal(720, camera.RequestedHeight);
        Assert.Equal(0, camera.LastCaptureWidth);
        Assert.Equal(0, camera.LastCaptureHeight);
        Assert.Equal(string.Empty, camera.LastCapturePixelFormat);
        Assert.Equal(0, camera.LastCaptureBytes);
    }

    [Fact]
    public void Constructor_AcceptsCustomDeviceAndDimensions()
    {
        var camera = new LinuxUsbPhotoCamera("/dev/video2", 640, 480);

        Assert.Equal("/dev/video2", camera.DevicePath);
        Assert.Equal(640, camera.RequestedWidth);
        Assert.Equal(480, camera.RequestedHeight);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_RejectsEmptyDevicePath(string? devicePath)
    {
        var exception = Assert.Throws<ArgumentException>(() => new LinuxUsbPhotoCamera(devicePath!));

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
            () => new LinuxUsbPhotoCamera(LinuxUsbPhotoCamera.DefaultDevicePath, width, 720));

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
            () => new LinuxUsbPhotoCamera(LinuxUsbPhotoCamera.DefaultDevicePath, 1280, height));

        Assert.Equal("height", exception.ParamName);
        Assert.Contains("must be positive", exception.Message);
    }

    [Fact]
    public void ExtractJpegPayload_ReturnsExactJpegBytes()
    {
        var frame = new byte[] { 0xFF, 0xD8, 0x01, 0x02, 0x03, 0xFF, 0xD9 };

        var result = LinuxUsbPhotoCamera.ExtractJpegPayload(frame);

        Assert.Equal(frame, result);
    }

    [Fact]
    public void ExtractJpegPayload_TrimsTrailingPaddingAfterEoi()
    {
        var frame = new byte[]
        {
            0xFF, 0xD8, 0x10, 0x20, 0xFF, 0xD9,
            0x00, 0x00, 0x55, 0xAA
        };

        var result = LinuxUsbPhotoCamera.ExtractJpegPayload(frame);

        Assert.Equal(new byte[] { 0xFF, 0xD8, 0x10, 0x20, 0xFF, 0xD9 }, result);
    }

    [Fact]
    public void ExtractJpegPayload_UsesFirstEoiAndTrimsTrailingBytes()
    {
        var frame = new byte[]
        {
            0xFF, 0xD8, 0x10, 0x20, 0xFF, 0xD9,
            0x30, 0xFF, 0xD9
        };

        var result = LinuxUsbPhotoCamera.ExtractJpegPayload(frame);

        Assert.Equal(new byte[] { 0xFF, 0xD8, 0x10, 0x20, 0xFF, 0xD9 }, result);
    }

    [Fact]
    public void ExtractJpegPayload_RejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => LinuxUsbPhotoCamera.ExtractJpegPayload(null!));
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 0xFF, 0xD8 })]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF })]
    public void ExtractJpegPayload_RejectsTooSmallFrame(byte[] frame)
    {
        var exception = Assert.Throws<InvalidDataException>(
            () => LinuxUsbPhotoCamera.ExtractJpegPayload(frame));

        Assert.Contains("too small", exception.Message);
    }

    [Theory]
    [InlineData(new byte[] { 0x00, 0xD8, 0x01, 0x02, 0xFF, 0xD9 })]
    [InlineData(new byte[] { 0xFF, 0x00, 0x01, 0x02, 0xFF, 0xD9 })]
    public void ExtractJpegPayload_RejectsMissingSoiMarker(byte[] frame)
    {
        var exception = Assert.Throws<InvalidDataException>(
            () => LinuxUsbPhotoCamera.ExtractJpegPayload(frame));

        Assert.Contains("SOI", exception.Message);
    }

    [Fact]
    public void ExtractJpegPayload_RejectsMissingEoiMarker()
    {
        var frame = new byte[] { 0xFF, 0xD8, 0x01, 0x02, 0x03, 0x04 };

        var exception = Assert.Throws<InvalidDataException>(
            () => LinuxUsbPhotoCamera.ExtractJpegPayload(frame));

        Assert.Contains("EOI", exception.Message);
    }
}
