using Meadow.Bridge;
using Meadow.Hardware;
using System;
using System.Threading;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a Bridge-backed digital output port for an STM32H5F5-owned Arduino VENTUNO Q header pin.
    /// </summary>
    /// <remarks>
    /// Construction configures the MCU pin as an output and applies the initial state using synchronous
    /// <c>meadow/ventunoq/v1/digital/configure</c> and <c>digital/write</c> RPCs. Each <see cref="DigitalOutputPortBase.State"/> setter
    /// performs one synchronous RPC round trip through the Arduino Router socket; the getter returns the last
    /// successfully written state without a round trip. RPC failures propagate as <see cref="BridgeException"/>
    /// subtypes and never fall back to Linux GPIO. If a setter RPC fails or times out after the MCU may already
    /// have applied the write, the cached getter state continues to report the last confirmed successful write
    /// until the next successful write; no MCU readback fallback is attempted.
    /// </remarks>
    public class BridgeDigitalOutputPort : ArduinoBridgeDigitalOutputPort<ArduinoVentunoQPinMode>
    {
        private readonly Action? _onDispose;
        private int _disposedNotified;

        internal BridgeDigitalOutputPort(
            BridgePin pin,
            ArduinoVentunoQCompanion companion,
            bool initialState,
            OutputType initialOutputType,
            Action? onDispose = null)
            : base(pin, companion, initialState, initialOutputType, ArduinoVentunoQPinMode.Output)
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
