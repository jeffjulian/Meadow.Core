using Meadow.Bridge;
using Meadow.Hardware;
using Meadow.Units;
using System;
using System.Linq;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a Bridge-backed PWM output port for an STM32H5F5-owned Arduino VENTUNO Q header pin.
    /// </summary>
    /// <remarks>
    /// The VENTUNO Q device tree fixes MCU PWM period at 2 ms (500 Hz), and the companion sketch configures
    /// 8-bit duty resolution (0..255) through <c>meadow/ventunoq/v1/pwm/write</c>. Requests for a frequency
    /// other than 500 Hz fail explicitly instead of being silently approximated. Each <see cref="Start"/>,
    /// <see cref="Stop"/>, or duty/inversion update while running performs one synchronous Bridge RPC round trip;
    /// <see cref="State"/> is the last known running state and does not perform an RPC. If an RPC fails or times
    /// out after the MCU may already have applied the change, the exception propagates and the cached
    /// <see cref="State"/>, <see cref="DutyCycle"/>, and <see cref="Inverted"/> getters continue to report the
    /// last confirmed values until the next successful update; no MCU readback fallback is attempted.
    /// </remarks>
    public class BridgePwmPort : PwmPortBase
    {
        /// <summary>
        /// The fixed VENTUNO Q MCU PWM frequency in hertz (2 ms period).
        /// </summary>
        public const double FixedFrequencyHertz = 500d;

        private const double FixedPeriodSeconds = 1d / FixedFrequencyHertz;

        private readonly BridgePin _pin;
        private readonly ArduinoVentunoQCompanion _companion;
        private double _dutyCycle;
        private bool _inverted;
        private bool _state;

        internal BridgePwmPort(
            BridgePin pin,
            ArduinoVentunoQCompanion companion,
            Frequency frequency,
            double dutyCycle,
            bool inverted)
            : base(pin, GetPwmChannel(pin))
        {
            _pin = pin;
            _companion = companion ?? throw new ArgumentNullException(nameof(companion));
            ValidateFrequency(frequency);
            ValidateDutyCycle(dutyCycle);
            _dutyCycle = dutyCycle;
            _inverted = inverted;
        }

        /// <inheritdoc/>
        public override bool Inverted
        {
            get => _inverted;
            set
            {
                if (_inverted == value)
                {
                    return;
                }

                if (_state)
                {
                    WriteDuty(_dutyCycle, value);
                }

                _inverted = value;
            }
        }

        /// <inheritdoc/>
        public override double DutyCycle
        {
            get => _dutyCycle;
            set
            {
                ValidateDutyCycle(value);
                if (_dutyCycle == value)
                {
                    return;
                }

                if (_state)
                {
                    WriteDuty(value, _inverted);
                }

                _dutyCycle = value;
            }
        }

        /// <inheritdoc/>
        /// <exception cref="PlatformNotSupportedException">Thrown when setting a frequency other than 500 Hz.</exception>
        public override Frequency Frequency
        {
            get => new Frequency(FixedFrequencyHertz, Frequency.UnitType.Hertz);
            set => ValidateFrequency(value);
        }

        /// <inheritdoc/>
        /// <exception cref="PlatformNotSupportedException">Thrown when setting a period other than 2 ms.</exception>
        public override TimePeriod Period
        {
            get => TimePeriod.FromSeconds(FixedPeriodSeconds);
            set
            {
                if (double.IsNaN(value.Seconds) || double.IsInfinity(value.Seconds)
                    || Math.Abs(value.Seconds - FixedPeriodSeconds) > 1e-6)
                {
                    throw new PlatformNotSupportedException(
                        $"VENTUNO Q MCU PWM period is fixed at {FixedPeriodSeconds * 1000d:0.###} ms (500 Hz) and cannot be set to {value.Seconds * 1000d:0.###} ms.");
                }
            }
        }

        /// <inheritdoc/>
        public override TimePeriod Duration
        {
            get => TimePeriod.FromSeconds(FixedPeriodSeconds * _dutyCycle);
            set
            {
                var duty = value.Seconds / FixedPeriodSeconds;
                if (double.IsNaN(duty) || duty < 0d || duty > 1d)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "PWM duration must be between zero and the fixed 2 ms period.");
                }

                DutyCycle = duty;
            }
        }

        /// <inheritdoc/>
        public override bool State => _state;

        /// <inheritdoc/>
        public override void Start()
        {
            WriteDuty(_dutyCycle, _inverted);
            _state = true;
        }

        /// <inheritdoc/>
        public override void Stop()
        {
            _companion.PwmWrite(_pin.LogicalPin, 0);
            _state = false;
        }

        private void WriteDuty(double dutyCycle, bool inverted)
        {
            ValidateDutyCycle(dutyCycle);
            var effectiveDuty = inverted ? 1d - dutyCycle : dutyCycle;
            var dutyByte = (int)Math.Round(effectiveDuty * 255d, MidpointRounding.AwayFromZero);
            _companion.PwmWrite(_pin.LogicalPin, Math.Clamp(dutyByte, 0, 255));
        }

        internal static void ValidateDutyCycle(double value)
        {
            if (double.IsNaN(value) || value < 0d || value > 1d)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "PWM duty cycle must be between 0.0 and 1.0.");
            }
        }

        internal static void ValidateFrequency(Frequency frequency)
        {
            var hertz = frequency.Hertz;
            if (!double.IsNaN(hertz) && !double.IsInfinity(hertz) && Math.Abs(hertz - FixedFrequencyHertz) < 0.0001d)
            {
                return;
            }

            throw new PlatformNotSupportedException(
                $"VENTUNO Q MCU PWM frequency is fixed at {FixedFrequencyHertz:0} Hz by the device tree; requested {hertz:0.###} Hz cannot be generated.");
        }

        internal static IPwmChannelInfo GetPwmChannel(BridgePin pin)
        {
            var channel = pin.SupportedChannels?.OfType<IPwmChannelInfo>().FirstOrDefault();
            if (channel == null)
            {
                throw new ArgumentException($"Pin '{pin.Name}' does not support PWM output on the Arduino VENTUNO Q.", nameof(pin));
            }

            return channel;
        }
    }
}
