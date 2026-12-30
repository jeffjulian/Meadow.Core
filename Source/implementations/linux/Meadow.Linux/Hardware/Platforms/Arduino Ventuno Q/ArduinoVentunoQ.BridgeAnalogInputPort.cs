using Meadow.Bridge;
using Meadow.Hardware;
using Meadow.Units;
using System;
using System.Threading;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a Bridge-backed analog input port for an STM32H5F5-owned Arduino VENTUNO Q A0-A5 pin.
    /// </summary>
    /// <remarks>
    /// The MCU sketch configures the ADC to the verified VENTUNO Q 12-bit resolution. Each <see cref="IAnalogInputPort.Read"/> call performs
    /// one synchronous <c>meadow/ventunoq/v1/analog/read</c> RPC round trip per sample and scales the raw
    /// 12-bit reading against <see cref="AnalogInputPortBase.ReferenceVoltage"/>. RPC failures propagate
    /// as <see cref="BridgeException"/> subtypes and never fall back to Linux IIO/GPIO.
    /// </remarks>
    public class BridgeAnalogInputPort : ArduinoBridgeAnalogInputPort<ArduinoVentunoQPinMode>
    {
        private const string BoardName = "VENTUNO Q";

        private readonly Action? _onDispose;
        private int _disposedNotified;

        internal BridgeAnalogInputPort(
            BridgePin pin,
            ArduinoVentunoQCompanion companion,
            int sampleCount,
            TimeSpan sampleInterval,
            Voltage referenceVoltage,
            Action? onDispose = null)
            : base(pin, companion, BoardName, sampleCount, sampleInterval, referenceVoltage)
        {
            _onDispose = onDispose;
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _disposedNotified, 1) == 0)
            {
                _onDispose?.Invoke();
            }

            base.Dispose(disposing);
        }
    }
}
