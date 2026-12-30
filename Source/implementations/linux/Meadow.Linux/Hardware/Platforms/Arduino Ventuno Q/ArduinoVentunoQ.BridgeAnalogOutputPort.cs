using Meadow.Bridge;
using Meadow.Hardware;
using Meadow.Units;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a Bridge-backed 12-bit DAC output port for an STM32H5F5-owned Arduino VENTUNO Q pin.
    /// </summary>
    /// <remarks>
    /// Only <c>A0</c>/DAC0 (logical pin 14) and <c>A1</c>/DAC1 (logical pin 15) are DAC-capable.
    /// <see cref="GenerateOutput(uint)"/> validates the raw value against the 12-bit full-scale range
    /// (<c>0..4095</c>) and sends one <c>meadow/ventunoq/v1/dac/write</c> RPC.
    /// RPC failures propagate as <see cref="Bridge.BridgeException"/> subtypes and never fall back to Linux
    /// IIO/GPIO paths. The nominal full-scale reference is 3.3 V until measured on hardware; the companion
    /// sketch clamps/validates the raw value but does not report a measured output voltage.
    /// </remarks>
    public class BridgeAnalogOutputPort : AnalogPortBase, IAnalogOutputPort
    {
        private readonly BridgePin _pin;
        private readonly ArduinoVentunoQCompanion _companion;
        private readonly Action? _onDispose;
        private int _disposedNotified;

        internal BridgeAnalogOutputPort(
            BridgePin pin,
            ArduinoVentunoQCompanion companion,
            Action? onDispose = null)
            : base(pin, GetAnalogChannel(pin))
        {
            _pin = pin;
            _companion = companion;
            _onDispose = onDispose;
        }

        /// <inheritdoc/>
        public Task GenerateOutput(uint digitalValue)
        {
            ThrowIfDisposed();
            if (digitalValue > ArduinoVentunoQCompanion.DacMaxRawValue)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(digitalValue),
                    digitalValue,
                    $"VENTUNO Q DAC raw output must be in the range 0..{ArduinoVentunoQCompanion.DacMaxRawValue} (12-bit).");
            }

            return _companion.DacWriteAsync(_pin.LogicalPin, (int)digitalValue);
        }

        /// <summary>
        /// Writes a voltage to the DAC using the nominal conversion helper and the supplied reference voltage.
        /// </summary>
        /// <param name="voltage">The requested output voltage.</param>
        /// <param name="referenceVoltage">The nominal full-scale reference voltage in volts. Defaults to 3.3 V.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task GenerateOutput(Voltage voltage, double referenceVoltage = ArduinoVentunoQCompanion.DacNominalReferenceVoltage)
        {
            ThrowIfDisposed();
            var raw = ArduinoVentunoQCompanion.DacVoltageToRaw(voltage.Volts, referenceVoltage);
            return _companion.DacWriteAsync(_pin.LogicalPin, raw);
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

        private void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposedNotified) != 0 || disposed)
            {
                throw new ObjectDisposedException(nameof(BridgeAnalogOutputPort));
            }
        }

        private static IAnalogChannelInfo GetAnalogChannel(BridgePin pin)
        {
            var channel = pin.SupportedChannels?.OfType<IAnalogChannelInfo>().FirstOrDefault();
            if (channel == null || !channel.OutputCapable)
            {
                throw new ArgumentException($"Pin '{pin.Name}' does not support analog output on the Arduino VENTUNO Q.", nameof(pin));
            }

            return channel;
        }
    }
}
