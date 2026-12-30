using Meadow;
using Meadow.Bridge;
using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ArduinoVentunoQFireworksMatrix;

public class MeadowApp : App<ArduinoVentunoQ>
{
    private const string FrameDelayEnvironmentVariable = "MEADOW_FIREWORKS_FRAME_DELAY_MS";
    private const string CompanionUnavailableFallbackReason = "companion wrapper is null or Bridge status is not available";
    private static readonly TimeSpan DefaultFrameDelay = TimeSpan.FromMilliseconds(50);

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

        var frames = FireworksFinale.BuildFrames();
        if (frames.Length == 0)
        {
            Resolver.Log.Error("The fireworks finale produced no animation frames.");
            Environment.ExitCode = 1;
            return;
        }

        var frameDelay = GetFrameDelay();
        Resolver.Log.Info(
            $"Prepared fireworks finale: {frames.Length} frames at {FireworksFinale.MatrixRows}x{FireworksFinale.MatrixColumns}, " +
            $"{FireworksFinale.GrayscaleBits}-bit grayscale ({FireworksFinale.MaxGrayLevel + 1} levels).");
        Resolver.Log.Info(
            $"Frame delay: {frameDelay.TotalMilliseconds.ToString("0.###", CultureInfo.InvariantCulture)} ms " +
            $"(configure with {FrameDelayEnvironmentVariable}, default {DefaultFrameDelay.TotalMilliseconds.ToString("0.###", CultureInfo.InvariantCulture)} ms).");
        Resolver.Log.Info("Starting fireworks finale loop. Press Ctrl+C to stop; the matrix is cleared and ended on exit.");

        using var stopCts = new CancellationTokenSource();
        using var sigtermRegistration = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            stopCts.Cancel();
        });
        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            stopCts.Cancel();
        };

        var matrixBegun = false;
        var grayscaleConfigured = false;
        Console.CancelKeyPress += cancelHandler;
        try
        {
            Resolver.Log.Info($"Calling {ArduinoVentunoQCompanion.MatrixBeginMethod}...");
            await companion.MatrixBeginAsync(cancellationToken: stopCts.Token);
            matrixBegun = true;

            Resolver.Log.Info(
                $"Calling {ArduinoVentunoQCompanion.MatrixGrayscaleBitsMethod} with {FireworksFinale.GrayscaleBits} bits...");
            await companion.MatrixGrayscaleConfigureAsync(FireworksFinale.GrayscaleBits, cancellationToken: stopCts.Token);
            grayscaleConfigured = true;

            var cycle = 0;
            while (!stopCts.IsCancellationRequested)
            {
                cycle++;
                Resolver.Log.Info(
                    $"Starting fireworks finale loop {cycle} ({frames.Length} frames, ~{FormatSeconds(TimeSpan.FromTicks(frameDelay.Ticks * frames.Length))} s)...");

                foreach (var frame in frames)
                {
                    stopCts.Token.ThrowIfCancellationRequested();
                    await companion.MatrixGrayscaleFrameAsync(frame, cancellationToken: stopCts.Token);

                    if (frameDelay > TimeSpan.Zero)
                    {
                        await Task.Delay(frameDelay, stopCts.Token);
                    }
                }

                Resolver.Log.Info($"Fireworks finale loop {cycle} complete.");
            }
        }
        catch (OperationCanceledException)
        {
            Resolver.Log.Info("Fireworks finale loop stopped by request.");
        }
        catch (BridgeException ex)
        {
            Resolver.Log.Error($"Fireworks finale Bridge operation failed ({ex.GetType().Name}): {ex.Message}");
            Environment.ExitCode = 1;
        }
        catch (Exception ex)
        {
            Resolver.Log.Error($"Fireworks finale operation failed ({ex.GetType().Name}): {ex.Message}");
            Environment.ExitCode = 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;

            if (matrixBegun)
            {
                try
                {
                    if (grayscaleConfigured)
                    {
                        Resolver.Log.Info($"Calling {ArduinoVentunoQCompanion.MatrixGrayscaleFrameMethod} with an all-zero frame...");
                        await companion.MatrixGrayscaleClearAsync();
                        Resolver.Log.Info("LED matrix cleared.");
                    }
                    else
                    {
                        Resolver.Log.Info($"Calling {ArduinoVentunoQCompanion.MatrixClearMethod}...");
                        await companion.MatrixClearAsync();
                        Resolver.Log.Info("LED matrix cleared.");
                    }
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

    private static TimeSpan GetFrameDelay()
    {
        var raw = Environment.GetEnvironmentVariable(FrameDelayEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return DefaultFrameDelay;
        }

        if (double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var milliseconds)
            && double.IsFinite(milliseconds)
            && milliseconds >= 0
            && milliseconds <= TimeSpan.MaxValue.TotalMilliseconds)
        {
            return TimeSpan.FromMilliseconds(milliseconds);
        }

        Resolver.Log.Warn(
            $"Ignoring invalid {FrameDelayEnvironmentVariable} value '{raw}'; expected a non-negative number of milliseconds. " +
            $"Using the default of {FormatMilliseconds(DefaultFrameDelay)} ms.");
        return DefaultFrameDelay;
    }

    private static string FormatSeconds(TimeSpan duration)
    {
        return duration.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string FormatMilliseconds(TimeSpan duration)
    {
        return duration.TotalMilliseconds.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
