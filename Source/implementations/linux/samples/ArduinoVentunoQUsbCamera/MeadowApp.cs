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
    private const string DefaultOutputPath = "/tmp/ventunoq-camera.jpg";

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
            var outputPath = GetEnvironmentValue(OutputEnvironmentVariable, DefaultOutputPath);
            var width = GetPositiveIntEnvironmentValue(WidthEnvironmentVariable, LinuxUsbPhotoCamera.DefaultWidth);
            var height = GetPositiveIntEnvironmentValue(HeightEnvironmentVariable, LinuxUsbPhotoCamera.DefaultHeight);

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
}
