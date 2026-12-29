using Meadow.Bridge;
using Meadow.Hardware;
using System;

namespace Meadow;

/// <summary>
/// Provides the shared Bridge-backed digital input port behavior for Arduino companion platforms.
/// </summary>
/// <typeparam name="TPinMode">The board-specific enum type used for digital pin modes.</typeparam>
public abstract class ArduinoBridgeDigitalInputPort<TPinMode> : DigitalInputPortBase
    where TPinMode : struct, Enum
{
    private readonly ArduinoBridgePin _pin;
    private readonly ArduinoBridgeCompanion<TPinMode> _companion;
    private readonly Func<ResistorMode, TPinMode> _mapResistorMode;
    private ResistorMode _resistor;

    internal ArduinoBridgeDigitalInputPort(
        ArduinoBridgePin pin,
        ArduinoBridgeCompanion<TPinMode> companion,
        ResistorMode resistorMode,
        Func<ResistorMode, TPinMode> mapResistorMode)
        : base(pin, GetDigitalChannel(pin))
    {
        _pin = pin;
        _companion = companion;
        _mapResistorMode = mapResistorMode;
        _resistor = resistorMode;

        _companion.DigitalConfigure(_pin.LogicalPin, _mapResistorMode(resistorMode));
    }

    /// <inheritdoc/>
    public override bool State => _companion.DigitalRead(_pin.LogicalPin);

    /// <inheritdoc/>
    /// <remarks>
    /// Setting this property reconfigures the MCU pin with a synchronous <c>digital/configure</c> RPC.
    /// <see cref="ResistorMode.Disabled"/> and the external resistor modes configure the pin as a plain input.
    /// </remarks>
    public override ResistorMode Resistor
    {
        get => _resistor;
        set
        {
            _companion.DigitalConfigure(_pin.LogicalPin, _mapResistorMode(value));
            _resistor = value;
        }
    }

    private static IDigitalChannelInfo GetDigitalChannel(ArduinoBridgePin pin)
    {
        foreach (var channel in pin.SupportedChannels ?? new IChannelInfo[0])
        {
            if (channel is DigitalChannelInfo digital)
            {
                return digital;
            }
        }

        return new DigitalChannelInfo(pin.Name);
    }
}
