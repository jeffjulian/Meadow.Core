using Meadow.Bridge;
using Meadow.Hardware;
using System;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a Bridge-backed digital output port for one channel of the four active-low MCU RGB LEDs.
    /// </summary>
    /// <remarks>
    /// <see cref="DigitalOutputPortBase.State"/> uses logical state: <c>true</c> illuminates the LED
    /// (the companion sketch drives the active-low MCU pin LOW) and <c>false</c> turns it off (pin HIGH).
    /// Construction sends one <c>meadow/ventunoq/v1/mcled/write</c> RPC with the initial state; each setter
    /// performs one synchronous RPC round trip. Failures propagate as <see cref="Bridge.BridgeException"/>
    /// subtypes and never fall back to Linux sysfs/gpiod LED control.
    /// </remarks>
    public class McLedOutputPort : DigitalOutputPortBase
    {
        private readonly McLedPin _pin;
        private readonly ArduinoVentunoQCompanion _companion;
        private volatile bool _state;

        internal McLedOutputPort(
            McLedPin pin,
            ArduinoVentunoQCompanion companion,
            bool initialState,
            OutputType initialOutputType = OutputType.PushPull)
            : base(pin, GetDigitalChannel(pin), initialState, initialOutputType)
        {
            ValidateMcLedPin(pin);
            if (initialOutputType != OutputType.PushPull)
            {
                throw new PlatformNotSupportedException(
                    $"Arduino VENTUNO Q MCU RGB LED pin '{pin.Name}' supports push-pull output only; " +
                    $"requested output type '{initialOutputType}' is not supported.");
            }

            _pin = pin;
            _companion = companion;
            _state = initialState;

            // The companion drives the active-low MCU LED pin based on logical state.
            _companion.McLedWrite(_pin.LedIndex, _pin.Channel, initialState);
        }

        /// <inheritdoc/>
        public override bool State
        {
            get => _state;
            set
            {
                if (disposed)
                {
                    throw new ObjectDisposedException(nameof(McLedOutputPort));
                }

                _companion.McLedWrite(_pin.LedIndex, _pin.Channel, value);
                _state = value;
            }
        }

        private static IDigitalChannelInfo GetDigitalChannel(McLedPin pin)
        {
            if (pin.SupportedChannels != null)
            {
                foreach (var channel in pin.SupportedChannels)
                {
                    if (channel is IDigitalChannelInfo digital)
                    {
                        return digital;
                    }
                }
            }

            return new DigitalChannelInfo(
                pin.Name,
                inputCapable: false,
                outputCapable: true,
                interruptCapable: false,
                pullDownCapable: false,
                pullUpCapable: false,
                inverseLogic: true);
        }
    }
}
