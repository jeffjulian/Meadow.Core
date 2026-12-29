using Meadow.Bridge;
using Meadow.Hardware;

namespace Meadow;

public partial class ArduinoUnoQ
{
    /// <summary>
    /// Represents a Bridge-backed digital output port for an STM32U585-owned Arduino UNO Q header pin.
    /// </summary>
    /// <remarks>
    /// Construction configures the MCU pin as an output and applies the initial state using synchronous
    /// <c>meadow/unoq/v1/digital/configure</c> and <c>digital/write</c> RPCs. Each <see cref="DigitalOutputPortBase.State"/> setter
    /// performs one synchronous RPC round trip through the Arduino Router socket; the getter returns the last
    /// successfully written state without a round trip. RPC failures propagate as <see cref="BridgeException"/>
    /// subtypes and never fall back to Linux GPIO. If a setter RPC fails or times out after the MCU may already
    /// have applied the write, the cached getter state continues to report the last confirmed successful write
    /// until the next successful write; no MCU readback fallback is attempted.
    /// </remarks>
    public class BridgeDigitalOutputPort : ArduinoBridgeDigitalOutputPort<ArduinoUnoQPinMode>
    {
        internal BridgeDigitalOutputPort(
            BridgePin pin,
            ArduinoUnoQCompanion companion,
            bool initialState,
            OutputType initialOutputType)
            : base(pin, companion, initialState, initialOutputType, ArduinoUnoQPinMode.Output)
        {
        }
    }
}
