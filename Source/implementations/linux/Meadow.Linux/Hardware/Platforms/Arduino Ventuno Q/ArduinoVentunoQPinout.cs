using Meadow.Hardware;
using System.Collections.Generic;

namespace Meadow.Pinouts;

/// <summary>
/// Defines the pinout configuration for an Arduino VENTUNO Q.
/// Exposes the twelve Linux MPU-owned onboard LED channels, the Linux-owned user button,
/// the twelve Bridge-backed MCU RGB LED channels, and the Bridge-backed logical header pins
/// (<c>D0</c>-<c>D21</c> and <c>A0</c>-<c>A5</c>) only when Bridge support has been initialized and is available.
/// </summary>
public class ArduinoVentunoQPinout : PinDefinitionBase, IPinDefinitions
{
    private readonly object _syncRoot = new();
    private bool _bridgeAvailable;
    private IList<IPin>? _allPins;

    internal ArduinoVentunoQPinout() { }

    /// <summary>
    /// Gets all exposed pins. When Bridge support is unavailable this contains only the twelve Linux LED pins.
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
                        Led1Red,
                        Led1Green,
                        Led1Blue,
                        Led2Red,
                        Led2Green,
                        Led2Blue,
                        Led3Red,
                        Led3Green,
                        Led3Blue,
                        Led4Red,
                        Led4Green,
                        Led4Blue
                    };

                    if (_bridgeAvailable)
                    {
                        for (var logicalPin = 0; logicalPin <= ArduinoVentunoQBridgePinInfo.MaxDigitalPin; logicalPin++)
                        {
                            pins.Add(CreateBridgePin($"D{logicalPin}", logicalPin));
                        }

                        for (var logicalPin = ArduinoVentunoQBridgePinInfo.FirstAnalogPin;
                             logicalPin <= ArduinoVentunoQBridgePinInfo.LastAnalogPin;
                             logicalPin++)
                        {
                            pins.Add(CreateBridgePin(ArduinoVentunoQBridgePinInfo.GetAnalogChannelName(logicalPin), logicalPin));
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

    internal IPin? ResolveExtendedPin(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var button = UserButton;
        if (string.Equals(button.Name, name, System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals($"{button.Key}", name, System.StringComparison.OrdinalIgnoreCase))
        {
            return button;
        }

        foreach (var pin in McLedPins)
        {
            if (string.Equals(pin.Name, name, System.StringComparison.OrdinalIgnoreCase) ||
                string.Equals($"{pin.Key}", name, System.StringComparison.OrdinalIgnoreCase))
            {
                return pin;
            }
        }

        return null;
    }

    private ArduinoVentunoQ.BridgePin CreateBridgePin(string name, int logicalPin)
    {
        return new ArduinoVentunoQ.BridgePin(Controller, name, name, logicalPin, CreateBridgeChannels(name, logicalPin));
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

        if (ArduinoVentunoQBridgePinInfo.IsAnalogCapable(logicalPin))
        {
            channels.Add(new AnalogChannelInfo(
                ArduinoVentunoQBridgePinInfo.GetAnalogChannelName(logicalPin),
                ArduinoVentunoQBridgePinInfo.AnalogResolutionBits,
                inputCapable: true,
                outputCapable: ArduinoVentunoQBridgePinInfo.IsDacCapable(logicalPin)));
        }

        if (ArduinoVentunoQBridgePinInfo.IsPwmCapable(logicalPin))
        {
            channels.Add(new PwmChannelInfo(
                name,
                timer: 0,
                timerChannel: 0,
                minimumFrequency: 500,
                maximumFrequency: 500));
        }

        if (ArduinoVentunoQBridgePinInfo.IsSpi0Clock(logicalPin))
        {
            channels.Add(new SpiChannelInfo("SPI0_SCK", SpiLineType.Clock, busNumber: 0));
        }
        else if (ArduinoVentunoQBridgePinInfo.IsSpi0Mosi(logicalPin))
        {
            channels.Add(new SpiChannelInfo("SPI0_MOSI", SpiLineType.MOSI, busNumber: 0));
        }
        else if (ArduinoVentunoQBridgePinInfo.IsSpi0Miso(logicalPin))
        {
            channels.Add(new SpiChannelInfo("SPI0_MISO", SpiLineType.MISO, busNumber: 0));
        }
        else if (ArduinoVentunoQBridgePinInfo.IsSpi0ChipSelect(logicalPin))
        {
            channels.Add(new SpiChannelInfo("SPI0_SS", SpiLineType.ChipSelect, busNumber: 0));
        }

        if (ArduinoVentunoQBridgePinInfo.IsI2c0Data(logicalPin))
        {
            channels.Add(new I2cChannelInfo("I2C0_SDA", I2cChannelFunctionType.Data, busNumber: 0));
        }
        else if (ArduinoVentunoQBridgePinInfo.IsI2c0Clock(logicalPin))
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

    private static IList<IChannelInfo> CreateMcLedChannels(string name)
    {
        return new IChannelInfo[]
        {
            new DigitalChannelInfo(
                name,
                inputCapable: false,
                outputCapable: true,
                interruptCapable: false,
                pullDownCapable: false,
                pullUpCapable: false,
                inverseLogic: true)
        };
    }

    private static IList<IChannelInfo> CreateUserButtonChannels(string name)
    {
        return new IChannelInfo[]
        {
            new DigitalChannelInfo(
                name,
                inputCapable: true,
                outputCapable: false,
                interruptCapable: false,
                pullDownCapable: true,
                pullUpCapable: true,
                inverseLogic: true)
        };
    }

    /// <summary>
    /// Represents the red channel of Linux RGB LED group 1 (LED class <c>pca963x:red</c>, alias <c>led1_r</c>).
    /// </summary>
    public IPin Led1Red => new ArduinoVentunoQ.LedPin(Controller, "pca963x:red", "Led1Red", "pca963x:red", CreateLedChannels("pca963x:red"));

    /// <summary>
    /// Represents the green channel of Linux RGB LED group 1 (LED class <c>pca963x:green</c>, alias <c>led1_g</c>).
    /// </summary>
    public IPin Led1Green => new ArduinoVentunoQ.LedPin(Controller, "pca963x:green", "Led1Green", "pca963x:green", CreateLedChannels("pca963x:green"));

    /// <summary>
    /// Represents the blue channel of Linux RGB LED group 1 (LED class <c>pca963x:blue</c>, alias <c>led1_b</c>).
    /// </summary>
    public IPin Led1Blue => new ArduinoVentunoQ.LedPin(Controller, "pca963x:blue", "Led1Blue", "pca963x:blue", CreateLedChannels("pca963x:blue"));

    /// <summary>
    /// Represents the red channel of Linux RGB LED group 2 (LED class <c>pca963x:red_1</c>, alias <c>led2_r</c>).
    /// </summary>
    public IPin Led2Red => new ArduinoVentunoQ.LedPin(Controller, "pca963x:red_1", "Led2Red", "pca963x:red_1", CreateLedChannels("pca963x:red_1"));

    /// <summary>
    /// Represents the green channel of Linux RGB LED group 2 (LED class <c>pca963x:green_1</c>, alias <c>led2_g</c>).
    /// </summary>
    public IPin Led2Green => new ArduinoVentunoQ.LedPin(Controller, "pca963x:green_1", "Led2Green", "pca963x:green_1", CreateLedChannels("pca963x:green_1"));

    /// <summary>
    /// Represents the blue channel of Linux RGB LED group 2 (LED class <c>pca963x:blue_1</c>, alias <c>led2_b</c>).
    /// </summary>
    public IPin Led2Blue => new ArduinoVentunoQ.LedPin(Controller, "pca963x:blue_1", "Led2Blue", "pca963x:blue_1", CreateLedChannels("pca963x:blue_1"));

    /// <summary>
    /// Represents the red channel of Linux RGB LED group 3 (LED class <c>pca963x:red_2</c>, alias <c>led3_r</c>).
    /// </summary>
    public IPin Led3Red => new ArduinoVentunoQ.LedPin(Controller, "pca963x:red_2", "Led3Red", "pca963x:red_2", CreateLedChannels("pca963x:red_2"));

    /// <summary>
    /// Represents the green channel of Linux RGB LED group 3 (LED class <c>pca963x:green_2</c>, alias <c>led3_g</c>).
    /// </summary>
    public IPin Led3Green => new ArduinoVentunoQ.LedPin(Controller, "pca963x:green_2", "Led3Green", "pca963x:green_2", CreateLedChannels("pca963x:green_2"));

    /// <summary>
    /// Represents the blue channel of Linux RGB LED group 3 (LED class <c>pca963x:blue_2</c>, alias <c>led3_b</c>).
    /// </summary>
    public IPin Led3Blue => new ArduinoVentunoQ.LedPin(Controller, "pca963x:blue_2", "Led3Blue", "pca963x:blue_2", CreateLedChannels("pca963x:blue_2"));

    /// <summary>
    /// Represents the red channel of Linux RGB LED group 4 (LED class <c>pca963x:red_3</c>, alias <c>led4_r</c>).
    /// </summary>
    public IPin Led4Red => new ArduinoVentunoQ.LedPin(Controller, "pca963x:red_3", "Led4Red", "pca963x:red_3", CreateLedChannels("pca963x:red_3"));

    /// <summary>
    /// Represents the green channel of Linux RGB LED group 4 (LED class <c>pca963x:green_3</c>, alias <c>led4_g</c>).
    /// </summary>
    public IPin Led4Green => new ArduinoVentunoQ.LedPin(Controller, "pca963x:green_3", "Led4Green", "pca963x:green_3", CreateLedChannels("pca963x:green_3"));

    /// <summary>
    /// Represents the blue channel of Linux RGB LED group 4 (LED class <c>pca963x:blue_3</c>, alias <c>led4_b</c>).
    /// </summary>
    public IPin Led4Blue => new ArduinoVentunoQ.LedPin(Controller, "pca963x:blue_3", "Led4Blue", "pca963x:blue_3", CreateLedChannels("pca963x:blue_3"));

    /// <summary>
    /// Represents the Linux-owned user button (<c>Home Key</c>) on <c>gpiochip2</c> line 79.
    /// </summary>
    /// <remarks>
    /// The device tree marks line 79 as active-low (<c>GPIO_ACTIVE_LOW</c>); the channel therefore reports
    /// <see cref="IDigitalChannelInfo.InverseLogic"/> as <c>true</c> and logical state <c>true</c> means pressed.
    /// The line is currently claimed by the kernel <c>gpio-keys</c> driver.
    /// </remarks>
    public ArduinoVentunoQ.UserButtonPin UserButton =>
        new ArduinoVentunoQ.UserButtonPin(Controller, "UserButton", "UserButton", ArduinoVentunoQ.UserButtonGpioChip, ArduinoVentunoQ.UserButtonGpioOffset, CreateUserButtonChannels("UserButton"));

    /// <summary>Gets the red channel of MCU RGB LED group 1.</summary>
    public ArduinoVentunoQ.McLedPin McLed1Red => CreateMcLedPin(0, 0, "McLed1Red");

    /// <summary>Gets the green channel of MCU RGB LED group 1.</summary>
    public ArduinoVentunoQ.McLedPin McLed1Green => CreateMcLedPin(0, 1, "McLed1Green");

    /// <summary>Gets the blue channel of MCU RGB LED group 1.</summary>
    public ArduinoVentunoQ.McLedPin McLed1Blue => CreateMcLedPin(0, 2, "McLed1Blue");

    /// <summary>Gets the red channel of MCU RGB LED group 2.</summary>
    public ArduinoVentunoQ.McLedPin McLed2Red => CreateMcLedPin(1, 0, "McLed2Red");

    /// <summary>Gets the green channel of MCU RGB LED group 2.</summary>
    public ArduinoVentunoQ.McLedPin McLed2Green => CreateMcLedPin(1, 1, "McLed2Green");

    /// <summary>Gets the blue channel of MCU RGB LED group 2.</summary>
    public ArduinoVentunoQ.McLedPin McLed2Blue => CreateMcLedPin(1, 2, "McLed2Blue");

    /// <summary>Gets the red channel of MCU RGB LED group 3.</summary>
    public ArduinoVentunoQ.McLedPin McLed3Red => CreateMcLedPin(2, 0, "McLed3Red");

    /// <summary>Gets the green channel of MCU RGB LED group 3.</summary>
    public ArduinoVentunoQ.McLedPin McLed3Green => CreateMcLedPin(2, 1, "McLed3Green");

    /// <summary>Gets the blue channel of MCU RGB LED group 3.</summary>
    public ArduinoVentunoQ.McLedPin McLed3Blue => CreateMcLedPin(2, 2, "McLed3Blue");

    /// <summary>Gets the red channel of MCU RGB LED group 4.</summary>
    public ArduinoVentunoQ.McLedPin McLed4Red => CreateMcLedPin(3, 0, "McLed4Red");

    /// <summary>Gets the green channel of MCU RGB LED group 4.</summary>
    public ArduinoVentunoQ.McLedPin McLed4Green => CreateMcLedPin(3, 1, "McLed4Green");

    /// <summary>Gets the blue channel of MCU RGB LED group 4.</summary>
    public ArduinoVentunoQ.McLedPin McLed4Blue => CreateMcLedPin(3, 2, "McLed4Blue");

    private ArduinoVentunoQ.McLedPin CreateMcLedPin(int ledIndex, int channel, string name)
    {
        return new ArduinoVentunoQ.McLedPin(Controller, name, name, ledIndex, channel, CreateMcLedChannels(name));
    }

    private IEnumerable<ArduinoVentunoQ.McLedPin> McLedPins
    {
        get
        {
            yield return McLed1Red;
            yield return McLed1Green;
            yield return McLed1Blue;
            yield return McLed2Red;
            yield return McLed2Green;
            yield return McLed2Blue;
            yield return McLed3Red;
            yield return McLed3Green;
            yield return McLed3Blue;
            yield return McLed4Red;
            yield return McLed4Green;
            yield return McLed4Blue;
        }
    }
}
