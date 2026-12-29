using Meadow.Bridge;
using Meadow.Hardware;
using Meadow.Units;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a Bridge-backed PWM output port for an STM32H5F5-owned Arduino VENTUNO Q header pin.
    /// </summary>
    /// <remarks>
    /// The VENTUNO Q device tree fixes MCU PWM period at 2 ms (500 Hz), and the companion sketch configures
    /// 8-bit duty resolution (0..255) through <c>meadow/ventunoq/v1/pwm/write</c>. Requests for a frequency
    /// other than 500 Hz fail explicitly instead of being silently approximated. Each <see cref="PwmPortBase.Start"/>,
    /// <see cref="PwmPortBase.Stop"/>, or duty/inversion update while running performs one synchronous Bridge RPC round trip;
    /// <see cref="PwmPortBase.State"/> is the last known running state and does not perform an RPC. If an RPC fails or times
    /// out after the MCU may already have applied the change, the exception propagates and the cached
    /// <see cref="PwmPortBase.State"/>, <see cref="PwmPortBase.DutyCycle"/>, and <see cref="PwmPortBase.Inverted"/> getters continue to report the
    /// last confirmed values until the next successful update; no MCU readback fallback is attempted.
    /// </remarks>
    public class BridgePwmPort : ArduinoBridgePwmPort<ArduinoVentunoQPinMode>
    {
        private const string BoardName = "VENTUNO Q";

        internal BridgePwmPort(
            BridgePin pin,
            ArduinoVentunoQCompanion companion,
            Frequency frequency,
            double dutyCycle,
            bool inverted)
            : base(pin, companion, BoardName, frequency, dutyCycle, inverted)
        {
        }

        internal static void ValidateFrequency(Frequency frequency)
        {
            ValidateFrequencyCore(frequency, BoardName);
        }

        internal static IPwmChannelInfo GetPwmChannel(BridgePin pin)
        {
            return GetPwmChannelCore(pin, BoardName);
        }
    }
}
