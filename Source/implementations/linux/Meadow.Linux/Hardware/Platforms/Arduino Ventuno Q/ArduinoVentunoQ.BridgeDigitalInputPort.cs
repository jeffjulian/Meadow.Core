using Meadow.Bridge;
using Meadow.Hardware;
using System;
using System.Threading;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a Bridge-backed digital input port for an STM32H5F5-owned Arduino VENTUNO Q header pin.
    /// </summary>
    /// <remarks>
    /// Construction configures the MCU pin input mode with <c>meadow/ventunoq/v1/digital/configure</c>.
    /// Every <see cref="DigitalInputPortBase.State"/> read performs one synchronous <c>digital/read</c> RPC round trip through
    /// the Arduino Router socket; values are not cached. RPC failures propagate as <see cref="BridgeException"/>
    /// subtypes and never fall back to Linux GPIO.
    /// </remarks>
    public class BridgeDigitalInputPort : ArduinoBridgeDigitalInputPort<ArduinoVentunoQPinMode>
    {
        private const string BoardName = "VENTUNO Q";

        private readonly Action? _onDispose;
        private int _disposedNotified;

        internal BridgeDigitalInputPort(
            BridgePin pin,
            ArduinoVentunoQCompanion companion,
            ResistorMode resistorMode,
            Action? onDispose = null)
            : base(pin, companion, resistorMode, MapResistorMode)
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

        internal static ArduinoVentunoQPinMode MapResistorMode(ResistorMode resistorMode)
        {
            return resistorMode switch
            {
                ResistorMode.Disabled or ResistorMode.ExternalPullDown or ResistorMode.ExternalPullUp => ArduinoVentunoQPinMode.Input,
                ResistorMode.InternalPullUp => ArduinoVentunoQPinMode.InputPullUp,
                ResistorMode.InternalPullDown => ArduinoVentunoQPinMode.InputPullDown,
                _ => throw new ArgumentOutOfRangeException(nameof(resistorMode), resistorMode, $"Unsupported resistor mode for the Arduino {BoardName} companion sketch.")
            };
        }
    }
}
