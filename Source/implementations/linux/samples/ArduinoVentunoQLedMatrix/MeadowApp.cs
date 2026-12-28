using Meadow;
using Meadow.Bridge;
using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

namespace ArduinoVentunoQLedMatrix;

public class MeadowApp : App<ArduinoVentunoQ>
{
    private const int MatrixRows = 8;
    private const int MatrixColumns = 13;
    private const int ExpectedLogoLitPixels = 45;
    private const string HoldSecondsEnvironmentVariable = "MEADOW_MATRIX_HOLD_SECONDS";
    private const string TestPatternEnvironmentVariable = "MEADOW_MATRIX_TEST_PATTERN";
    private const string CompanionUnavailableFallbackReason = "companion wrapper is null or Bridge status is not available";
    private static readonly TimeSpan DefaultHoldDuration = TimeSpan.FromSeconds(15);

    public override async Task Run()
    {
        try
        {
            await RunCoreAsync();
        }
        finally
        {
            MeadowOS.TerminateRun();
        }
    }

    private async Task RunCoreAsync()
    {
        var bridgeStatus = Device.BridgeStatus;
        var companion = Device.BridgeCompanion;

        Resolver.Log.Info($"Model: {Device.Information.Model}");
        Resolver.Log.Info($"OS: {Device.Information.OSVersion}");
        Resolver.Log.Info($"Platform: {Device.Information.Platform}");
        Resolver.Log.Info($"Bridge state: {bridgeStatus.State}");
        Resolver.Log.Info($"Bridge initialized: {bridgeStatus.IsInitialized}");
        Resolver.Log.Info($"Bridge available: {bridgeStatus.IsAvailable}");
        Resolver.Log.Info($"Bridge socket path: {bridgeStatus.SocketPath ?? "<unknown>"}");
        Resolver.Log.Info($"Bridge protocol version: {bridgeStatus.ProtocolVersion ?? "<not negotiated>"}");
        Resolver.Log.Info($"Bridge unavailable reason: {bridgeStatus.UnavailableReason ?? "<none>"}");
        Resolver.Log.Info($"Bridge companion: {(companion != null ? "available" : "null")}");

        if (!bridgeStatus.IsAvailable || companion is null)
        {
            Resolver.Log.Error(
                "Arduino VENTUNO Q Bridge is unavailable, so the MCU-owned LED matrix cannot be driven. " +
                "This sample goes only through the Bridge companion and does not fall back to local Linux GPIO, SPI, or emulation. " +
                "Deploy and start the companion sketch from Source/implementations/linux/companion/ArduinoVentunoQMeadowBridge so the " +
                $"'{ArduinoVentunoQCompanion.ProtocolVersion}' protocol (including '{ArduinoVentunoQCompanion.InfoMethod}') is registered with arduino-router, " +
                "ensure arduino-router is running, and ensure this process has permission to access the router Unix socket " +
                $"('{bridgeStatus.SocketPath ?? ArduinoRouterClient.DefaultSocketPath}', typically root:arduino-router 0660, so the board account may need approved socket access). " +
                $"Unavailable reason: {bridgeStatus.UnavailableReason ?? CompanionUnavailableFallbackReason}");
            Environment.ExitCode = 1;
            return;
        }

        byte[] logoFrame;
        try
        {
            logoFrame = LoadLogoFrame();
            Resolver.Log.Info(
                $"Loaded logo frame from Assets/wilderness-logo-13x8.packed.txt: {logoFrame.Length} bytes, {CountLitPixels(logoFrame)} lit pixels: {FormatFrame(logoFrame)}");
        }
        catch (Exception ex)
        {
            Resolver.Log.Error(
                $"Failed to load or validate the Wilderness Labs logo frame asset: {ex.GetType().Name}: {ex.Message}");
            Environment.ExitCode = 1;
            return;
        }

        var testPattern = Environment.GetEnvironmentVariable(TestPatternEnvironmentVariable)?.Trim();
        byte[] frame;
        string frameDescription;
        if (IsOrientationTestPattern(testPattern))
        {
            frame = BuildCornerTestFrame();
            frameDescription = "orientation test pattern (top-left L: row 0 cols 0-2, row 1 col 0)";
        }
        else
        {
            if (!string.IsNullOrEmpty(testPattern))
            {
                Resolver.Log.Warn(
                    $"Ignoring unrecognized {TestPatternEnvironmentVariable} value '{testPattern}'; " +
                    "expected 'corner' or 'orientation'. Displaying the Wilderness Labs logo instead.");
            }

            frame = logoFrame;
            frameDescription = "Wilderness Labs logo";
        }

        var holdDuration = GetHoldDuration();
        Resolver.Log.Info($"Selected frame: {frameDescription} ({frame.Length} bytes): {FormatFrame(frame)}");
        Resolver.Log.Info(
            $"Hold duration: {FormatSeconds(holdDuration)} seconds (configure with {HoldSecondsEnvironmentVariable}, default {FormatSeconds(DefaultHoldDuration)}).");

        var matrixBegun = false;
        try
        {
            Resolver.Log.Info($"Calling {ArduinoVentunoQCompanion.MatrixBeginMethod}...");
            await companion.MatrixBeginAsync();
            matrixBegun = true;

            Resolver.Log.Info($"Calling {ArduinoVentunoQCompanion.MatrixFrameMethod} with {frame.Length} bytes...");
            await companion.MatrixFrameAsync(frame);
            Resolver.Log.Info($"LED matrix frame displayed successfully: {frameDescription}.");

            if (holdDuration > TimeSpan.Zero)
            {
                Resolver.Log.Info($"Holding frame for {FormatSeconds(holdDuration)} seconds...");
                await Task.Delay(holdDuration);
                Resolver.Log.Info("Hold complete.");
            }
            else
            {
                Resolver.Log.Info("Hold duration is 0 seconds; clearing immediately.");
            }
        }
        catch (BridgeException ex)
        {
            Resolver.Log.Error($"LED matrix Bridge operation failed ({ex.GetType().Name}): {ex.Message}");
            Environment.ExitCode = 1;
        }
        catch (Exception ex)
        {
            Resolver.Log.Error($"LED matrix operation failed ({ex.GetType().Name}): {ex.Message}");
            Environment.ExitCode = 1;
        }
        finally
        {
            if (matrixBegun)
            {
                try
                {
                    Resolver.Log.Info($"Calling {ArduinoVentunoQCompanion.MatrixClearMethod}...");
                    await companion.MatrixClearAsync();
                    Resolver.Log.Info("LED matrix cleared.");
                }
                catch (Exception ex)
                {
                    Resolver.Log.Error($"LED matrix clear failed during cleanup ({ex.GetType().Name}): {ex.Message}");
                    Environment.ExitCode = 1;
                }

                try
                {
                    Resolver.Log.Info($"Calling {ArduinoVentunoQCompanion.MatrixEndMethod}...");
                    await companion.MatrixEndAsync();
                    Resolver.Log.Info("LED matrix ended.");
                }
                catch (Exception ex)
                {
                    Resolver.Log.Error($"LED matrix end failed during cleanup ({ex.GetType().Name}): {ex.Message}");
                    Environment.ExitCode = 1;
                }
            }
        }
    }

    private static byte[] LoadLogoFrame()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "wilderness-logo-13x8.packed.txt");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"Logo frame asset was not found at '{path}'. Build the sample so the Assets folder is copied next to the executable.",
                path);
        }

        var tokens = File.ReadAllText(path).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var frame = new byte[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            if (!byte.TryParse(tokens[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out frame[i]))
            {
                throw new InvalidDataException(
                    $"Logo frame asset '{path}' contains invalid hex byte '{tokens[i]}' at token index {i}.");
            }
        }

        if (frame.Length != ArduinoVentunoQCompanion.LedMatrixFrameBytes)
        {
            throw new InvalidDataException(
                $"Logo frame asset '{path}' packed to {frame.Length} bytes; expected exactly {ArduinoVentunoQCompanion.LedMatrixFrameBytes} bytes for the {MatrixRows}x{MatrixColumns} LED matrix.");
        }

        var litPixels = CountLitPixels(frame);
        if (litPixels != ExpectedLogoLitPixels)
        {
            throw new InvalidDataException(
                $"Logo frame asset '{path}' has {litPixels} lit pixels; expected {ExpectedLogoLitPixels} lit pixels as documented in Assets/README.md.");
        }

        return frame;
    }

    private static int CountLitPixels(byte[] frame)
    {
        var count = 0;
        foreach (var value in frame)
        {
            var bits = value;
            while (bits != 0)
            {
                count += bits & 1;
                bits >>= 1;
            }
        }

        return count;
    }

    private static bool IsOrientationTestPattern(string? setting)
    {
        return string.Equals(setting, "corner", StringComparison.OrdinalIgnoreCase)
            || string.Equals(setting, "orientation", StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] BuildCornerTestFrame()
    {
        var frame = new byte[ArduinoVentunoQCompanion.LedMatrixFrameBytes];
        SetPixel(frame, row: 0, column: 0);
        SetPixel(frame, row: 0, column: 1);
        SetPixel(frame, row: 0, column: 2);
        SetPixel(frame, row: 1, column: 0);
        return frame;
    }

    private static void SetPixel(byte[] frame, int row, int column)
    {
        var index = row * MatrixColumns + column;
        frame[index / 8] |= (byte)(1 << (index % 8));
    }

    private static TimeSpan GetHoldDuration()
    {
        var raw = Environment.GetEnvironmentVariable(HoldSecondsEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return DefaultHoldDuration;
        }

        if (double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            && double.IsFinite(seconds)
            && seconds >= 0
            && seconds <= TimeSpan.MaxValue.TotalSeconds)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        Resolver.Log.Warn(
            $"Ignoring invalid {HoldSecondsEnvironmentVariable} value '{raw}'; expected a non-negative number of seconds. " +
            $"Using the default of {FormatSeconds(DefaultHoldDuration)} seconds.");
        return DefaultHoldDuration;
    }

    private static string FormatFrame(byte[] frame)
    {
        return BitConverter.ToString(frame).Replace('-', ' ');
    }

    private static string FormatSeconds(TimeSpan duration)
    {
        return duration.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
