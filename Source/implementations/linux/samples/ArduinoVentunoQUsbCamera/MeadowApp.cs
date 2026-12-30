using Meadow;
using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

namespace ArduinoVentunoQUsbCamera;

public class MeadowApp : App<ArduinoVentunoQ>
{
    private const string DeviceEnvironmentVariable = "MEADOW_CAMERA_DEVICE";
    private const string OutputEnvironmentVariable = "MEADOW_CAMERA_OUTPUT";
    private const string WidthEnvironmentVariable = "MEADOW_CAMERA_WIDTH";
    private const string HeightEnvironmentVariable = "MEADOW_CAMERA_HEIGHT";
    private const string ModeEnvironmentVariable = "MEADOW_CAMERA_MODE";
    private const string FramesPerSecondEnvironmentVariable = "MEADOW_CAMERA_FPS";
    private const string DurationSecondsEnvironmentVariable = "MEADOW_CAMERA_DURATION_SECONDS";
    private const string DefaultPhotoOutputPath = "/tmp/ventunoq-camera.jpg";
    private const string DefaultVideoOutputPath = "/tmp/ventunoq-camera.avi";
    private const int DefaultDurationSeconds = 3;

    public override async Task Run()
    {
        try
        {
            var bridge = Device.BridgeStatus;
            Resolver.Log.Info($"Model: {Device.Information.Model}");
            Resolver.Log.Info($"OS: {Device.Information.OSVersion}");
            Resolver.Log.Info($"Platform: {Device.Information.Platform}");
            Resolver.Log.Info($"Bridge state: {bridge.State}");
            Resolver.Log.Info("Camera ownership: USB camera is on the Linux MPU and is accessed through V4L2; the MCU companion sketch is not required.");

            var devicePath = GetEnvironmentValue(DeviceEnvironmentVariable, LinuxUsbPhotoCamera.DefaultDevicePath);
            var width = GetPositiveIntEnvironmentValue(WidthEnvironmentVariable, LinuxUsbPhotoCamera.DefaultWidth);
            var height = GetPositiveIntEnvironmentValue(HeightEnvironmentVariable, LinuxUsbPhotoCamera.DefaultHeight);
            var mode = GetModeEnvironmentValue();

            if (mode == CameraMode.Video)
            {
                await RecordVideo(devicePath, width, height);
            }
            else
            {
                await CapturePhoto(devicePath, width, height);
            }
        }
        catch (Exception ex)
        {
            Resolver.Log.Error($"USB camera capture failed ({ex.GetType().Name}): {ex.Message}");
            Environment.ExitCode = 1;
        }
        finally
        {
            MeadowOS.TerminateRun();
        }
    }

    private static async Task CapturePhoto(string devicePath, int width, int height)
    {
        var outputPath = GetEnvironmentValue(OutputEnvironmentVariable, DefaultPhotoOutputPath);
        var camera = new LinuxUsbPhotoCamera(devicePath, width, height);
        Resolver.Log.Info($"Capturing still image from '{camera.DevicePath}' at {camera.RequestedWidth}x{camera.RequestedHeight}...");

        var jpeg = await camera.CapturePhoto();

        var fullOutputPath = Path.GetFullPath(outputPath);
        var outputDirectory = Path.GetDirectoryName(fullOutputPath);
        if (!string.IsNullOrEmpty(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        await File.WriteAllBytesAsync(fullOutputPath, jpeg);

        Resolver.Log.Info(
            $"Captured {camera.LastCaptureWidth}x{camera.LastCaptureHeight} {camera.LastCapturePixelFormat} frame " +
            $"({camera.LastCaptureBytes} bytes JPEG).");
        Resolver.Log.Info($"Saved capture to {fullOutputPath}");
    }

    private static async Task RecordVideo(string devicePath, int width, int height)
    {
        var outputPath = GetEnvironmentValue(OutputEnvironmentVariable, DefaultVideoOutputPath);
        var framesPerSecond = GetPositiveIntEnvironmentValue(
            FramesPerSecondEnvironmentVariable,
            LinuxUsbVideoCamera.DefaultFramesPerSecond);
        var durationSeconds = GetPositiveIntEnvironmentValue(
            DurationSecondsEnvironmentVariable,
            DefaultDurationSeconds);

        var camera = new LinuxUsbVideoCamera(devicePath, width, height, framesPerSecond);
        Resolver.Log.Info(
            $"Recording {durationSeconds}s of video from '{camera.DevicePath}' at " +
            $"{camera.RequestedWidth}x{camera.RequestedHeight} @ {camera.RequestedFramesPerSecond} fps...");

        var recording = await camera.RecordVideoAsync(outputPath, TimeSpan.FromSeconds(durationSeconds));

        Resolver.Log.Info(string.Format(
            CultureInfo.InvariantCulture,
            "Recorded {0} frames at {1}x{2} {3} ({4:0.###} fps, {5:0.###}s playback, {6} bytes AVI).",
            recording.FrameCount,
            recording.Width,
            recording.Height,
            recording.PixelFormat,
            recording.FramesPerSecond,
            recording.Duration.TotalSeconds,
            recording.Bytes));
        Resolver.Log.Info($"Saved recording to {recording.OutputPath}");
    }

    private static CameraMode GetModeEnvironmentValue()
    {
        var raw = Environment.GetEnvironmentVariable(ModeEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return CameraMode.Photo;
        }

        var trimmed = raw.Trim();
        if (string.Equals(trimmed, "photo", StringComparison.OrdinalIgnoreCase))
        {
            return CameraMode.Photo;
        }

        if (string.Equals(trimmed, "video", StringComparison.OrdinalIgnoreCase))
        {
            return CameraMode.Video;
        }

        Resolver.Log.Warn($"Ignoring invalid {ModeEnvironmentVariable} value '{raw}'; expected 'photo' or 'video'. Using photo mode.");
        return CameraMode.Photo;
    }

    private static string GetEnvironmentValue(string name, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private static int GetPositiveIntEnvironmentValue(string name, int fallback)
    {
        var raw = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0)
        {
            return value;
        }

        Resolver.Log.Warn($"Ignoring invalid {name} value '{raw}'; expected a positive integer. Using default {fallback}.");
        return fallback;
    }

    private enum CameraMode
    {
        Photo,
        Video
    }
}
