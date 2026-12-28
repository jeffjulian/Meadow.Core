using Meadow.Hardware;
using System.Collections.Generic;

namespace Meadow.Pinouts;

/// <summary>
/// Defines the pinout configuration for an Arduino UNO Q.
/// Exposes the six Linux MPU-owned onboard LED channels, plus the Bridge-backed logical header pins
/// (<c>D0</c>-<c>D21</c> and <c>A0</c>-<c>A5</c>) only when Bridge support has been initialized and is available.
/// </summary>
public class ArduinoUnoQPinout : PinDefinitionBase, IPinDefinitions
{
    private readonly object _syncRoot = new();
    private bool _bridgeAvailable;
    private IList<IPin>? _allPins;

    internal ArduinoUnoQPinout() { }

    /// <summary>
    /// Gets all exposed pins. When Bridge support is unavailable this contains only the six Linux LED pins.
    /// </summary>
    public override IList<IPin> AllPins
    {
        get
        {
            lock (_syncRoot)
            {
                if (_allPins == null)
                {
                    var pins = new List<IPin>
                    {
                        UserRed1,
                        UserGreen1,
                        UserBlue1,
                        PanicRed2,
                        WlanGreen2,
                        BtBlue2
                    };

                    if (_bridgeAvailable)
                    {
                        for (var logicalPin = 0; logicalPin <= ArduinoUnoQBridgePinInfo.MaxDigitalPin; logicalPin++)
                        {
                            pins.Add(CreateBridgePin($"D{logicalPin}", logicalPin));
                        }

                        for (var logicalPin = ArduinoUnoQBridgePinInfo.FirstAnalogPin;
                             logicalPin <= ArduinoUnoQBridgePinInfo.LastAnalogPin;
                             logicalPin++)
                        {
                            pins.Add(CreateBridgePin(ArduinoUnoQBridgePinInfo.GetAnalogChannelName(logicalPin), logicalPin));
                        }
                    }

                    _allPins = pins;
                }

                return _allPins;
            }
        }
    }

    internal void SetBridgeAvailable(bool available)
    {
        lock (_syncRoot)
        {
            if (_bridgeAvailable == available)
            {
                return;
            }

            _bridgeAvailable = available;
            _allPins = null;
        }
    }

    private ArduinoUnoQ.BridgePin CreateBridgePin(string name, int logicalPin)
    {
        return new ArduinoUnoQ.BridgePin(Controller, name, name, logicalPin, CreateBridgeChannels(name, logicalPin));
    }

    private static IList<IChannelInfo> CreateBridgeChannels(string name, int logicalPin)
    {
        var channels = new List<IChannelInfo>
        {
            new DigitalChannelInfo(
                name,
                inputCapable: true,
                outputCapable: true,
                interruptCapable: false,
                pullDownCapable: true,
                pullUpCapable: true)
        };

        if (ArduinoUnoQBridgePinInfo.IsAnalogCapable(logicalPin))
        {
            channels.Add(new AnalogChannelInfo(
                ArduinoUnoQBridgePinInfo.GetAnalogChannelName(logicalPin),
                ArduinoUnoQBridgePinInfo.AnalogResolutionBits,
                inputCapable: true,
                outputCapable: false));
        }

        if (ArduinoUnoQBridgePinInfo.IsPwmCapable(logicalPin))
        {
            channels.Add(new PwmChannelInfo(
                name,
                timer: 0,
                timerChannel: 0,
                minimumFrequency: 500,
                maximumFrequency: 500));
        }

        if (ArduinoUnoQBridgePinInfo.IsSpi0Clock(logicalPin))
        {
            channels.Add(new SpiChannelInfo("SPI0_SCK", SpiLineType.Clock, busNumber: 0));
        }
        else if (ArduinoUnoQBridgePinInfo.IsSpi0Mosi(logicalPin))
        {
            channels.Add(new SpiChannelInfo("SPI0_MOSI", SpiLineType.MOSI, busNumber: 0));
        }
        else if (ArduinoUnoQBridgePinInfo.IsSpi0Miso(logicalPin))
        {
            channels.Add(new SpiChannelInfo("SPI0_MISO", SpiLineType.MISO, busNumber: 0));
        }
        else if (ArduinoUnoQBridgePinInfo.IsSpi0ChipSelect(logicalPin))
        {
            channels.Add(new SpiChannelInfo("SPI0_SS", SpiLineType.ChipSelect, busNumber: 0));
        }

        if (ArduinoUnoQBridgePinInfo.IsI2c0Data(logicalPin))
        {
            channels.Add(new I2cChannelInfo("I2C0_SDA", I2cChannelFunctionType.Data, busNumber: 0));
        }
        else if (ArduinoUnoQBridgePinInfo.IsI2c0Clock(logicalPin))
        {
            channels.Add(new I2cChannelInfo("I2C0_SCL", I2cChannelFunctionType.Clock, busNumber: 0));
        }

        return channels;
    }

    private static IList<IChannelInfo> CreateLedChannels(string ledClassName)
    {
        return new IChannelInfo[]
        {
            new DigitalChannelInfo(
                ledClassName,
                inputCapable: false,
                outputCapable: true,
                interruptCapable: false,
                pullDownCapable: false,
                pullUpCapable: false)
        };
    }

    /// <summary>
    /// Represents the red channel of RGB LED 1 (LED class <c>unoq:user-red1</c>).
    /// </summary>
    public IPin UserRed1 => new ArduinoUnoQ.LedPin(Controller, "unoq:user-red1", "UserRed1", "unoq:user-red1", CreateLedChannels("unoq:user-red1"));

    /// <summary>
    /// Represents the green channel of RGB LED 1 (LED class <c>unoq:user-green1</c>).
    /// </summary>
    public IPin UserGreen1 => new ArduinoUnoQ.LedPin(Controller, "unoq:user-green1", "UserGreen1", "unoq:user-green1", CreateLedChannels("unoq:user-green1"));

    /// <summary>
    /// Represents the blue channel of RGB LED 1 (LED class <c>unoq:user-blue1</c>).
    /// </summary>
    public IPin UserBlue1 => new ArduinoUnoQ.LedPin(Controller, "unoq:user-blue1", "UserBlue1", "unoq:user-blue1", CreateLedChannels("unoq:user-blue1"));

    /// <summary>
    /// Represents the red/panic channel of RGB LED 2 (LED class <c>unoq:panic-red2</c>).
    /// </summary>
    public IPin PanicRed2 => new ArduinoUnoQ.LedPin(Controller, "unoq:panic-red2", "PanicRed2", "unoq:panic-red2", CreateLedChannels("unoq:panic-red2"));

    /// <summary>
    /// Represents the green/WLAN channel of RGB LED 2 (LED class <c>unoq:wlan-green2</c>).
    /// </summary>
    public IPin WlanGreen2 => new ArduinoUnoQ.LedPin(Controller, "unoq:wlan-green2", "WlanGreen2", "unoq:wlan-green2", CreateLedChannels("unoq:wlan-green2"));

    /// <summary>
    /// Represents the blue/Bluetooth channel of RGB LED 2 (LED class <c>unoq:bt-blue2</c>).
    /// </summary>
    public IPin BtBlue2 => new ArduinoUnoQ.LedPin(Controller, "unoq:bt-blue2", "BtBlue2", "unoq:bt-blue2", CreateLedChannels("unoq:bt-blue2"));
}
