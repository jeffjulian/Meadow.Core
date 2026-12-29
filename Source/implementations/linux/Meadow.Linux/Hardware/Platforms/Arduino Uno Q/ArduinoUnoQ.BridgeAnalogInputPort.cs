using Meadow.Bridge;
using Meadow.Hardware;
using Meadow.Units;
using System;

namespace Meadow;

public partial class ArduinoUnoQ
{
    /// <summary>
    /// Represents a Bridge-backed analog input port for an STM32U585-owned Arduino UNO Q A0-A5 pin.
    /// </summary>
    /// <remarks>
    /// The MCU sketch configures the ADC to 14-bit resolution. Each <see cref="IAnalogInputPort.Read"/> call performs
    /// one synchronous <c>meadow/unoq/v1/analog/read</c> RPC round trip per sample and scales the raw
    /// 14-bit reading against <see cref="AnalogInputPortBase.ReferenceVoltage"/>. RPC failures propagate
    /// as <see cref="BridgeException"/> subtypes and never fall back to Linux IIO/GPIO.
    /// </remarks>
    public class BridgeAnalogInputPort : ArduinoBridgeAnalogInputPort<ArduinoUnoQPinMode>
    {
        private const string BoardName = "UNO Q";

        internal BridgeAnalogInputPort(
            BridgePin pin,
            ArduinoUnoQCompanion companion,
            int sampleCount,
            TimeSpan sampleInterval,
            Voltage referenceVoltage)
            : base(pin, companion, BoardName, sampleCount, sampleInterval, referenceVoltage)
        {
        }
    }
}
