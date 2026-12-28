using Meadow;
using Meadow.Bridge;
using Meadow.Foundation.Grove.Relays;
using Meadow.Hardware;
using Meadow.Peripherals.Relays;
using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

namespace ArduinoVentunoQRelayMatrix;

public class MeadowApp : App<ArduinoVentunoQ>
{
    private const int RelayCount = 4;
    private const int QwiicBusNumber = 1;
    private const byte DefaultRelayI2cAddress = 0x11;
    private const string HoldSecondsEnvironmentVariable = "MEADOW_RELAY_HOLD_SECONDS";
    private const string RelayAddressEnvironmentVariable = "MEADOW_RELAY_I2C_ADDRESS";
    private const string CompanionUnavailableFallbackReason = "companion wrapper is null or Bridge status is not available";
    private static readonly TimeSpan DefaultHoldDuration = TimeSpan.FromSeconds(5);
    private static readonly string[] DigitAssetNames =
    {
        "relay-1-13x8.packed.txt",
        "relay-2-13x8.packed.txt",
        "relay-3-13x8.packed.txt",
        "relay-4-13x8.packed.txt"
    };
    private static readonly int[] ExpectedDigitLitPixels = { 10, 14, 14, 14 };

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
                "Arduino VENTUNO Q Bridge is unavailable, so the Qwiic relay board and MCU-owned LED matrix cannot be driven. " +
                "This sample goes only through the Bridge companion and does not fall back to local Linux GPIO, I2C, SPI, or emulation. " +
                "Deploy and start the companion sketch from Source/implementations/linux/companion/ArduinoVentunoQMeadowBridge so the " +
                $"'{ArduinoVentunoQCompanion.ProtocolVersion}' protocol (including '{ArduinoVentunoQCompanion.InfoMethod}') is registered with arduino-router, " +
                "ensure arduino-router is running, and ensure this process has permission to access the router Unix socket " +
                $"('{bridgeStatus.SocketPath ?? ArduinoRouterClient.DefaultSocketPath}', typically root:arduino-router 0660, so the board account may need approved socket access). " +
                $"Unavailable reason: {bridgeStatus.UnavailableReason ?? CompanionUnavailableFallbackReason}");
            Environment.ExitCode = 1;
            return;
        }

        byte[][] digitFrames;
        try
        {
            digitFrames = LoadDigitFrames();
            for (var index = 0; index < RelayCount; index++)
            {
                Resolver.Log.Info(
                    $"Loaded relay {index + 1} digit frame from Assets/{DigitAssetNames[index]}: " +
                    $"{digitFrames[index].Length} bytes, {CountLitPixels(digitFrames[index])} lit pixels: {FormatFrame(digitFrames[index])}");
            }
        }
        catch (Exception ex)
        {
            Resolver.Log.Error(
                $"Failed to load or validate the relay digit frame assets: {ex.GetType().Name}: {ex.Message}");
            Environment.ExitCode = 1;
            return;
        }

        var holdDuration = GetHoldDuration();
        var relayAddress = GetRelayAddress();
        Resolver.Log.Info(
            $"Relay hold duration per channel: {FormatSeconds(holdDuration)} seconds " +
            $"(configure with {HoldSecondsEnvironmentVariable}, default {FormatSeconds(DefaultHoldDuration)}).");
        Resolver.Log.Info(
            $"Qwiic I2C: bus {QwiicBusNumber}, address 0x{relayAddress:X2} ({relayAddress}), " +
            $"speed {I2cBusSpeed.Standard} ({(int)I2cBusSpeed.Standard} Hz).");

        II2cBus? i2cBus = null;
        FourChannelSpdtRelay? relay = null;
        var matrixBegun = false;
        try
        {
            Resolver.Log.Info($"Creating Qwiic I2C bus {QwiicBusNumber} through the Bridge...");
            i2cBus = Device.CreateI2cBus(QwiicBusNumber, I2cBusSpeed.Standard);

            Resolver.Log.Info($"Initializing Grove 4-Channel SPDT Relay driver at 0x{relayAddress:X2}...");
            relay = new FourChannelSpdtRelay(i2cBus, relayAddress);
            var firmwareVersion = relay.GetFirmwareVersion();
            Resolver.Log.Info(
                $"Grove 4-Channel SPDT Relay ready on Qwiic I2C bus {QwiicBusNumber} at 0x{relayAddress:X2}; " +
                $"firmware version: {firmwareVersion}.");

            relay.SetAllOff();
            Resolver.Log.Info("All four relays turned off.");

            Resolver.Log.Info($"Calling {ArduinoVentunoQCompanion.MatrixBeginMethod}...");
            await companion.MatrixBeginAsync();
            matrixBegun = true;

            for (var relayIndex = 0; relayIndex < RelayCount; relayIndex++)
            {
                var relayNumber = relayIndex + 1;

                if (relayIndex > 0)
                {
                    relay.Relays[relayIndex - 1].State = RelayState.Open;
                    Resolver.Log.Info($"Relay {relayNumber - 1} OFF (open).");
                }

                relay.Relays[relayIndex].State = RelayState.Closed;
                Resolver.Log.Info($"Relay {relayNumber} ON (closed).");

                Resolver.Log.Info(
                    $"Calling {ArduinoVentunoQCompanion.MatrixFrameMethod} with relay {relayNumber} digit frame...");
                await companion.MatrixFrameAsync(digitFrames[relayIndex]);
                Resolver.Log.Info($"LED matrix displaying relay number {relayNumber}.");

                if (holdDuration > TimeSpan.Zero)
                {
                    Resolver.Log.Info(
                        $"Leaving relay {relayNumber} running for {FormatSeconds(holdDuration)} seconds...");
                    await Task.Delay(holdDuration);
                    Resolver.Log.Info($"Hold complete for relay {relayNumber}.");
                }
                else
                {
                    Resolver.Log.Info("Hold duration is 0 seconds; advancing immediately.");
                }
            }

            Resolver.Log.Info("Relay sequence complete: relays 1 through 4 were cycled in order.");
        }
        catch (BridgeException ex)
        {
            Resolver.Log.Error($"Relay/matrix Bridge operation failed ({ex.GetType().Name}): {ex.Message}");
            Environment.ExitCode = 1;
        }
        catch (Exception ex)
        {
            Resolver.Log.Error($"Relay/matrix operation failed ({ex.GetType().Name}): {ex.Message}");
            Environment.ExitCode = 1;
        }
        finally
        {
            if (relay != null)
            {
                try
                {
                    relay.SetAllOff();
                    Resolver.Log.Info("All relays turned off during cleanup.");
                }
                catch (Exception ex)
                {
                    Resolver.Log.Error($"Relay cleanup failed ({ex.GetType().Name}): {ex.Message}");
                    Environment.ExitCode = 1;
                }
            }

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

            i2cBus?.Dispose();
        }
    }

    private static byte[][] LoadDigitFrames()
    {
        var frames = new byte[RelayCount][];
        for (var index = 0; index < RelayCount; index++)
        {
            frames[index] = LoadPackedFrame(DigitAssetNames[index], ExpectedDigitLitPixels[index]);
        }

        return frames;
    }

    private static byte[] LoadPackedFrame(string assetName, int expectedLitPixels)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", assetName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"Relay digit frame asset was not found at '{path}'. Build the sample so the Assets folder is copied next to the executable.",
                path);
        }

        var tokens = File.ReadAllText(path).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var frame = new byte[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            if (!byte.TryParse(tokens[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out frame[i]))
            {
                throw new InvalidDataException(
                    $"Relay digit frame asset '{path}' contains invalid hex byte '{tokens[i]}' at token index {i}.");
            }
        }

        if (frame.Length != ArduinoVentunoQCompanion.LedMatrixFrameBytes)
        {
            throw new InvalidDataException(
                $"Relay digit frame asset '{path}' packed to {frame.Length} bytes; expected exactly {ArduinoVentunoQCompanion.LedMatrixFrameBytes} bytes for the 8x13 LED matrix.");
        }

        var litPixels = CountLitPixels(frame);
        if (litPixels != expectedLitPixels)
        {
            throw new InvalidDataException(
                $"Relay digit frame asset '{path}' has {litPixels} lit pixels; expected {expectedLitPixels} lit pixels as documented in Assets/README.md.");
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

    private static byte GetRelayAddress()
    {
        var raw = Environment.GetEnvironmentVariable(RelayAddressEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return DefaultRelayI2cAddress;
        }

        var trimmed = raw.Trim();
        byte parsedAddress = 0;
        var parsed = trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? byte.TryParse(trimmed[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out parsedAddress)
            : byte.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedAddress);

        if (parsed && parsedAddress >= 1 && parsedAddress <= 127)
        {
            return parsedAddress;
        }

        Resolver.Log.Warn(
            $"Ignoring invalid {RelayAddressEnvironmentVariable} value '{raw}'; expected a 7-bit I2C address from 1 to 127 " +
            $"in decimal or 0x-prefixed hex. Using the default 0x{DefaultRelayI2cAddress:X2} ({DefaultRelayI2cAddress}).");
        return DefaultRelayI2cAddress;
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
