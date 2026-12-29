using Meadow;
using Meadow.Hardware;
using Meadow.Pinouts;
using Meadow.Units;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace ArduinoVentunoQDiagnostics;

public class MeadowApp : App<ArduinoVentunoQ>
{
    private const string DefaultDeviceTreePath = "/proc/device-tree";
    private const string DeviceTreePathEnvironmentVariable = "MEADOW_DEVICETREE_PATH";
    private const string LedsRoot = "/sys/class/leds";
    private static readonly TimeSpan LedToggleDelay = TimeSpan.FromMilliseconds(750);

    public override Task Initialize()
    {
        Resolver.Log.Info($"Model: {Device.Information.Model}");
        Resolver.Log.Info($"OS: {Device.Information.OSVersion}");
        Resolver.Log.Info($"Platform: {Device.Information.Platform}");
        var deviceTreePath = GetDeviceTreePath();
        var compatiblePath = Path.Combine(deviceTreePath, "compatible");
        var modelPath = Path.Combine(deviceTreePath, "model");
        Resolver.Log.Info($"Detected compatible ({compatiblePath}): {TryReadText(compatiblePath, replaceNul: true) ?? "<unavailable>"}");
        Resolver.Log.Info($"Detected model ({modelPath}): {TryReadText(modelPath, replaceNul: true) ?? "<unavailable>"}");
        Resolver.Log.Info($"Capabilities: Wi-Fi={Device.Capabilities.Network.HasWiFi}, Ethernet={Device.Capabilities.Network.HasEthernet}, Analog={Device.Capabilities.Analog.HasAdc}, Storage={Device.Capabilities.Storage.HasSd}");
        Resolver.Log.Info($"Pin count: {Device.Pins.AllPins.Count}");

        var bridge = Device.BridgeStatus;
        Resolver.Log.Info($"Bridge state: {bridge.State}");
        Resolver.Log.Info($"Bridge initialized: {bridge.IsInitialized}");
        Resolver.Log.Info($"Bridge available: {bridge.IsAvailable}");
        Resolver.Log.Info($"Bridge socket path: {bridge.SocketPath ?? "<unknown>"}");
        Resolver.Log.Info($"Bridge protocol version: {bridge.ProtocolVersion ?? "<not negotiated>"}");
        Resolver.Log.Info($"Bridge unavailable reason: {bridge.UnavailableReason ?? "<none>"}");
        Resolver.Log.Info($"Bridge companion: {(Device.BridgeCompanion != null ? "available" : "null")}");

        foreach (var (property, pin) in GetLeds())
        {
            LogLedDiagnostics(property, pin);
        }

        return Task.CompletedTask;
    }

    public override async Task Run()
    {
        foreach (var (property, pin) in GetLeds())
        {
            var trigger = TryReadText(Path.Combine(LedsRoot, pin.Name, "trigger"));
            if (TryGetActiveTrigger(trigger, out var activeTrigger))
            {
                Resolver.Log.Warn(
                    $"Skipping LED {property} ({pin.Name}) toggle: active kernel trigger '{activeTrigger}' is selected; " +
                    "writing brightness 0 would detach the trigger. Clear the trigger explicitly by writing 'none' to its trigger file before toggling.");
                continue;
            }

            Resolver.Log.Info($"Toggling {property} ({pin.Name})");
            using var port = Device.CreateDigitalOutputPort(pin, false);
            port.State = true;
            VerifyStateReadback(property, pin, port, expected: true);
            await Task.Delay(LedToggleDelay);
            port.State = false;
            VerifyStateReadback(property, pin, port, expected: false);
            await Task.Delay(LedToggleDelay);
        }

        var clock = Device.Pins.Led1Red;
        var copi = Device.Pins.Led1Green;
        var cipo = Device.Pins.Led1Blue;
        var spiSpeed = new Frequency(1, Frequency.UnitType.Megahertz);
        var spiConfig = new SpiClockConfiguration(spiSpeed, SpiClockConfiguration.Mode.Mode0);
        var reservedRouterPin = new LinuxFlexiPin(null, "gpiochip2-line79", "gpiochip2-line79", 79, "gpiochip2", 79);

        VerifyUnsupportedApi(() => Device.CreateDigitalOutputPort(reservedRouterPin), "General GPIO digital output is rejected");
        VerifyUnsupportedApi(() => Device.CreateDigitalInputPort(reservedRouterPin), "General GPIO digital input is rejected");
        VerifyUnsupportedApi(() => Device.CreateDigitalInterruptPort(reservedRouterPin, InterruptMode.EdgeBoth, ResistorMode.Disabled), "General GPIO interrupt is rejected");
        VerifyUnsupportedApi(() => Device.CreateBiDirectionalPort(reservedRouterPin), "General GPIO bi-directional port is rejected");
        VerifyUnsupportedApi(() => Device.CreateCounter(reservedRouterPin, InterruptMode.EdgeFalling), "General GPIO counter is rejected");
        VerifyUnsupportedApi(() => Device.CreateDigitalSignalAnalyzer(reservedRouterPin, false), "General GPIO signal analyzer is rejected");
        VerifyUnsupportedApi(() => Device.CreateDigitalInputPort(clock), "LED digital input is rejected");
        VerifyUnsupportedApi(() => Device.CreateDigitalInterruptPort(clock, InterruptMode.EdgeBoth, ResistorMode.Disabled), "LED interrupt is rejected");
        VerifyUnsupportedApi(() => Device.CreateAnalogInputPort(clock), "Analog input is rejected");
        VerifyUnsupportedApi(() => Device.CreateAnalogInputArray(clock), "Analog input array is rejected");
        VerifyUnsupportedApi(() => Device.CreatePwmPort(clock, new Frequency(500, Frequency.UnitType.Hertz)), "LED PWM is rejected");
        VerifyUnsupportedApi(() => Device.CreateI2cBus(new[] { clock, copi }, I2cBusSpeed.Standard), "I2C pin-array overload is rejected");
        VerifyUnsupportedApi(() => Device.CreateI2cBus(clock, copi, I2cBusSpeed.Standard), "I2C pin overload is rejected");
        VerifyUnsupportedApi(() => Device.CreateSpiBus(clock, copi, cipo, spiConfig), "SPI configuration overload is rejected");
        VerifyUnsupportedApi(() => Device.CreateSpiBus(clock, copi, cipo, spiSpeed), "SPI speed overload is rejected");
        VerifyUnsupportedApi(() => Device.CreateSpiBus(clock, copi, cipo, SpiClockConfiguration.Mode.Mode0, spiSpeed), "SPI mode overload is rejected");
        VerifyUnsupportedApi(() => Device.CreateSerialPort(SerialPortName.Create("/dev/ttySTM0", Device)), "Reserved ttySTM0 serial port is rejected");

        if (Device.BridgeStatus.IsAvailable && Device.BridgeCompanion != null)
        {
            VerifyBridgeAvailableSurface(spiSpeed);
        }
        else
        {
            VerifyBridgeUnavailableSurface(spiSpeed);
        }

        Resolver.Log.Info("Diagnostics complete.");
        MeadowOS.TerminateRun();
    }

    private (string Property, IPin Pin)[] GetLeds()
    {
        return new (string Property, IPin Pin)[]
        {
            (nameof(ArduinoVentunoQPinout.Led1Red), Device.Pins.Led1Red),
            (nameof(ArduinoVentunoQPinout.Led1Green), Device.Pins.Led1Green),
            (nameof(ArduinoVentunoQPinout.Led1Blue), Device.Pins.Led1Blue),
            (nameof(ArduinoVentunoQPinout.Led2Red), Device.Pins.Led2Red),
            (nameof(ArduinoVentunoQPinout.Led2Green), Device.Pins.Led2Green),
            (nameof(ArduinoVentunoQPinout.Led2Blue), Device.Pins.Led2Blue),
            (nameof(ArduinoVentunoQPinout.Led3Red), Device.Pins.Led3Red),
            (nameof(ArduinoVentunoQPinout.Led3Green), Device.Pins.Led3Green),
            (nameof(ArduinoVentunoQPinout.Led3Blue), Device.Pins.Led3Blue),
            (nameof(ArduinoVentunoQPinout.Led4Red), Device.Pins.Led4Red),
            (nameof(ArduinoVentunoQPinout.Led4Green), Device.Pins.Led4Green),
            (nameof(ArduinoVentunoQPinout.Led4Blue), Device.Pins.Led4Blue),
        };
    }

    private static void LogLedDiagnostics(string property, IPin pin)
    {
        var ledRoot = Path.Combine(LedsRoot, pin.Name);
        var maxBrightness = TryReadText(Path.Combine(ledRoot, "max_brightness")) ?? "<unavailable>";
        var trigger = TryReadText(Path.Combine(ledRoot, "trigger"));

        Resolver.Log.Info($"LED {property} ({pin.Name}): max_brightness={maxBrightness}, trigger={trigger ?? "<unavailable>"}");

        if (TryGetActiveTrigger(trigger, out var activeTrigger))
        {
            Resolver.Log.Warn(
                $"LED {property} ({pin.Name}) has active trigger '{activeTrigger}'; brightness writes may be overridden and " +
                "writing brightness 0 would detach the trigger. The platform does not change trigger state; State = false is guarded on Arduino VENTUNO Q ports.");
        }
    }

    private static bool TryGetActiveTrigger(string? trigger, out string? activeTrigger)
    {
        activeTrigger = null;
        if (trigger == null)
        {
            return false;
        }

        var open = trigger.IndexOf('[');
        if (open < 0)
        {
            return false;
        }

        var close = trigger.IndexOf(']', open + 1);
        if (close < 0)
        {
            return false;
        }

        var selected = trigger.Substring(open + 1, close - open - 1).Trim();
        if (selected.Length == 0 || string.Equals(selected, "none", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        activeTrigger = selected;
        return true;
    }

    private static void VerifyStateReadback(string property, IPin pin, IDigitalOutputPort port, bool expected)
    {
        var actual = port.State;
        if (actual != expected)
        {
            Resolver.Log.Warn(
                $"State readback mismatch for LED {property} ({pin.Name}): wrote {expected}, read {actual}.");
        }
    }

    private static string GetDeviceTreePath()
    {
        var overridePath = Environment.GetEnvironmentVariable(DeviceTreePathEnvironmentVariable);
        return string.IsNullOrWhiteSpace(overridePath) ? DefaultDeviceTreePath : overridePath;
    }

    private static string? TryReadText(string path, bool replaceNul = false)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var text = File.ReadAllText(path);
            if (replaceNul)
            {
                text = text.Replace('\0', ' ');
            }

            return text.Trim();
        }
        catch
        {
            return null;
        }
    }

    private void VerifyBridgeUnavailableSurface(Frequency spiSpeed)
    {
        VerifyUnsupportedApi(() => Device.GetPin("D13"), "GetPin(D13) is rejected when Bridge is unavailable", typeof(KeyNotFoundException));
        VerifyUnsupportedApi(() => Device.CreateI2cBus(), "Default I2C is rejected when Bridge is unavailable");
        VerifyUnsupportedApi(() => Device.CreateI2cBus(1, I2cBusSpeed.Standard), "I2C bus-number overload is rejected when Bridge is unavailable");
        VerifyUnsupportedApi(() => Device.CreateSpiBus(0, spiSpeed), "SPI bus-number overload is rejected when Bridge is unavailable");
    }

    private void VerifyBridgeAvailableSurface(Frequency spiSpeed)
    {
        var d13 = Device.GetPin("D13");
        if (d13 is ArduinoVentunoQ.BridgePin d13Pin && d13Pin.LogicalPin == 13)
        {
            Resolver.Log.Info($"PASS: GetPin(D13) returns Bridge-backed pin '{d13Pin.Name}' (logical pin {d13Pin.LogicalPin})");
        }
        else
        {
            Resolver.Log.Error($"FAIL: GetPin(D13) returned '{d13.GetType().Name}' instead of an ArduinoVentunoQ.BridgePin");
        }

        var a0 = Device.GetPin("A0");
        if (a0 is ArduinoVentunoQ.BridgePin a0Pin && a0Pin.LogicalPin == 14 && a0Pin.IsAnalogCapable)
        {
            Resolver.Log.Info($"PASS: GetPin(A0) returns analog-capable Bridge pin '{a0Pin.Name}' (logical pin {a0Pin.LogicalPin})");
        }
        else
        {
            Resolver.Log.Error("FAIL: GetPin(A0) did not return an analog-capable ArduinoVentunoQ.BridgePin at logical pin 14");
        }

        var d3 = Device.GetPin("D3");
        if (d3 is ArduinoVentunoQ.BridgePin d3Pin && d3Pin.IsPwmCapable)
        {
            Resolver.Log.Info($"PASS: GetPin(D3) returns PWM-capable Bridge pin '{d3Pin.Name}' (logical pin {d3Pin.LogicalPin})");
        }
        else
        {
            Resolver.Log.Error("FAIL: GetPin(D3) did not return a PWM-capable ArduinoVentunoQ.BridgePin");
        }

        var d10 = Device.GetPin("D10");
        if (d10 is ArduinoVentunoQ.BridgePin d10Pin && !d10Pin.IsPwmCapable)
        {
            Resolver.Log.Info("PASS: GetPin(D10) reports non-PWM metadata (overlay has no D10 PWM channel)");
        }
        else
        {
            Resolver.Log.Error("FAIL: GetPin(D10) unexpectedly reported PWM capability");
        }

        if (Device.Pins.AllPins.Count == 40)
        {
            Resolver.Log.Info("PASS: Bridge pinout exposes 40 pins (12 LED + 22 D0-D21 + 6 A0-A5)");
        }
        else
        {
            Resolver.Log.Error($"FAIL: expected 40 pins with Bridge available, found {Device.Pins.AllPins.Count}");
        }

        VerifyUnsupportedApi(() => Device.CreateDigitalInterruptPort(d13, InterruptMode.EdgeBoth, ResistorMode.Disabled), "Bridge pin interrupt is rejected");
        VerifyUnsupportedApi(() => Device.CreateBiDirectionalPort(d13), "Bridge pin bi-directional port is rejected");
        VerifyUnsupportedApi(() => Device.CreateCounter(d13, InterruptMode.EdgeFalling), "Bridge pin counter is rejected");
        VerifyUnsupportedApi(() => Device.CreateDigitalSignalAnalyzer(d13, false), "Bridge pin signal analyzer is rejected");
        VerifyUnsupportedApi(() => Device.CreateAnalogInputPort(d13), "Digital-only Bridge pin analog input is rejected");
        VerifyUnsupportedApi(() => Device.CreateI2cBus(3, I2cBusSpeed.Standard), "Unsupported Bridge I2C bus 3 is rejected");
        VerifyUnsupportedApi(() => Device.CreateSpiBus(1, spiSpeed), "Unsupported Bridge SPI bus 1 is rejected");
        VerifyUnsupportedApi(() => Device.CreatePwmPort(Device.GetPin("D4"), new Frequency(500, Frequency.UnitType.Hertz)), "Non-PWM Bridge pin D4 is rejected");
        VerifyUnsupportedApi(() => Device.CreatePwmPort(d10, new Frequency(500, Frequency.UnitType.Hertz)), "Bridge pin D10 PWM is rejected (no overlay PWM channel)");
    }

    private static void VerifyUnsupportedApi(Action action, string description, Type? expectedExceptionType = null)
    {
        expectedExceptionType ??= typeof(PlatformNotSupportedException);

        try
        {
            action();
            Resolver.Log.Error($"FAIL: {description} - no exception was thrown");
        }
        catch (Exception ex) when (ex.GetType() == expectedExceptionType)
        {
            Resolver.Log.Info($"PASS: {description} - {ex.Message}");
        }
        catch (Exception ex)
        {
            Resolver.Log.Error($"FAIL: {description} - expected {expectedExceptionType.Name}, got {ex.GetType().Name}: {ex.Message}");
        }
    }
}
