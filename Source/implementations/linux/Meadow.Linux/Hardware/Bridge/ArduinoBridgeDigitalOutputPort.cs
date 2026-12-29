using Meadow.Bridge;
using Meadow.Hardware;
using System;

namespace Meadow;

/// <summary>
/// Provides the shared Bridge-backed digital output port behavior for Arduino companion platforms.
/// </summary>
/// <typeparam name="TPinMode">The board-specific enum type used for digital pin modes.</typeparam>
public abstract class ArduinoBridgeDigitalOutputPort<TPinMode> : DigitalOutputPortBase
    where TPinMode : struct, Enum
{
    private readonly ArduinoBridgePin _pin;
    private readonly ArduinoBridgeCompanion<TPinMode> _companion;
    private volatile bool _state;

    internal ArduinoBridgeDigitalOutputPort(
        ArduinoBridgePin pin,
        ArduinoBridgeCompanion<TPinMode> companion,
        bool initialState,
        OutputType initialOutputType,
        TPinMode outputMode)
        : base(pin, GetDigitalChannel(pin), initialState, initialOutputType)
    {
        _pin = pin;
        _companion = companion;
        _state = initialState;

        _companion.DigitalConfigure(_pin.LogicalPin, outputMode);
        _companion.DigitalWrite(_pin.LogicalPin, initialState);
    }

    /// <inheritdoc/>
    public override bool State
    {
        get => _state;
        set
        {
            _companion.DigitalWrite(_pin.LogicalPin, value);
            _state = value;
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
