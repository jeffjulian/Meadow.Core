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
    /// Every <see cref="DigitalInputPortBase.State"/> read performs one synchronous <c>digital/read</c> RPC round trip through
    /// the Arduino Router socket; values are not cached. RPC failures propagate as <see cref="BridgeException"/>
    /// subtypes and never fall back to Linux GPIO.
    /// </remarks>
    public class BridgeDigitalInputPort : ArduinoBridgeDigitalInputPort<ArduinoUnoQPinMode>
    {
        private const string BoardName = "UNO Q";

        internal BridgeDigitalInputPort(
            BridgePin pin,
            ArduinoUnoQCompanion companion,
            ResistorMode resistorMode)
            : base(pin, companion, resistorMode, MapResistorMode)
        {
        }

        internal static ArduinoUnoQPinMode MapResistorMode(ResistorMode resistorMode)
        {
            return resistorMode switch
            {
                ResistorMode.Disabled or ResistorMode.ExternalPullDown or ResistorMode.ExternalPullUp => ArduinoUnoQPinMode.Input,
                ResistorMode.InternalPullUp => ArduinoUnoQPinMode.InputPullUp,
                ResistorMode.InternalPullDown => ArduinoUnoQPinMode.InputPullDown,
                _ => throw new ArgumentOutOfRangeException(nameof(resistorMode), resistorMode, $"Unsupported resistor mode for the Arduino {BoardName} companion sketch.")
            };
        }
    }
}
