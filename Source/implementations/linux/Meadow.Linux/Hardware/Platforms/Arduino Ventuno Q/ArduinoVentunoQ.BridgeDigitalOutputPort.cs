using Meadow.Bridge;
using Meadow.Hardware;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a Bridge-backed digital output port for an STM32H5F5-owned Arduino VENTUNO Q header pin.
    /// </summary>
    /// <remarks>
    /// Construction configures the MCU pin as an output and applies the initial state using synchronous
    /// <c>meadow/ventunoq/v1/digital/configure</c> and <c>digital/write</c> RPCs. Each <see cref="State"/> setter
    /// performs one synchronous RPC round trip through the Arduino Router socket; the getter returns the last
    /// successfully written state without a round trip. RPC failures propagate as <see cref="BridgeException"/>
    /// subtypes and never fall back to Linux GPIO. If a setter RPC fails or times out after the MCU may already
    /// have applied the write, the cached getter state continues to report the last confirmed successful write
    /// until the next successful write; no MCU readback fallback is attempted.
    /// </remarks>
    public class BridgeDigitalOutputPort : DigitalOutputPortBase
    {
        private readonly BridgePin _pin;
        private readonly ArduinoVentunoQCompanion _companion;
        private volatile bool _state;

        internal BridgeDigitalOutputPort(
            BridgePin pin,
            ArduinoVentunoQCompanion companion,
            bool initialState,
            OutputType initialOutputType)
            : base(pin, GetDigitalChannel(pin), initialState, initialOutputType)
        {
            _pin = pin;
            _companion = companion;
            _state = initialState;

            _companion.DigitalConfigure(_pin.LogicalPin, ArduinoVentunoQPinMode.Output);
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

        private static IDigitalChannelInfo GetDigitalChannel(BridgePin pin)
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
}
