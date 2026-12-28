using Meadow.Bridge;
using Meadow.Hardware;
using System;

namespace Meadow;

public partial class ArduinoUnoQ
{
    /// <summary>
    /// Represents a Bridge-backed digital input port for an STM32U585-owned Arduino UNO Q header pin.
    /// </summary>
    /// <remarks>
    /// Construction configures the MCU pin input mode with <c>meadow/unoq/v1/digital/configure</c>.
    /// Every <see cref="State"/> read performs one synchronous <c>digital/read</c> RPC round trip through
    /// the Arduino Router socket; values are not cached. RPC failures propagate as <see cref="BridgeException"/>
    /// subtypes and never fall back to Linux GPIO.
    /// </remarks>
    public class BridgeDigitalInputPort : DigitalInputPortBase
    {
        private readonly BridgePin _pin;
        private readonly ArduinoUnoQCompanion _companion;
        private ResistorMode _resistor;

        internal BridgeDigitalInputPort(
            BridgePin pin,
            ArduinoUnoQCompanion companion,
            ResistorMode resistorMode)
            : base(pin, GetDigitalChannel(pin))
        {
            _pin = pin;
            _companion = companion;
            _resistor = resistorMode;

            _companion.DigitalConfigure(_pin.LogicalPin, MapResistorMode(resistorMode));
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
                _companion.DigitalConfigure(_pin.LogicalPin, MapResistorMode(value));
                _resistor = value;
            }
        }

        internal static ArduinoUnoQPinMode MapResistorMode(ResistorMode resistorMode)
        {
            return resistorMode switch
            {
                ResistorMode.Disabled or ResistorMode.ExternalPullDown or ResistorMode.ExternalPullUp => ArduinoUnoQPinMode.Input,
                ResistorMode.InternalPullUp => ArduinoUnoQPinMode.InputPullUp,
                ResistorMode.InternalPullDown => ArduinoUnoQPinMode.InputPullDown,
                _ => throw new ArgumentOutOfRangeException(nameof(resistorMode), resistorMode, "Unsupported resistor mode for the Arduino UNO Q companion sketch.")
            };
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
