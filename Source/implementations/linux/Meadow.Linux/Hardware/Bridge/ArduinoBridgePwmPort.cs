using Meadow.Bridge;
using Meadow.Hardware;
using Meadow.Units;
using System;
using System.Linq;

namespace Meadow;

/// <summary>
/// Provides the shared Bridge-backed PWM output port behavior for Arduino companion platforms.
/// </summary>
/// <typeparam name="TPinMode">The board-specific enum type used for digital pin modes.</typeparam>
public abstract class ArduinoBridgePwmPort<TPinMode> : PwmPortBase
    where TPinMode : struct, Enum
{
    /// <summary>
    /// The fixed MCU PWM frequency in hertz (2 ms period) for the supported Arduino boards.
    /// </summary>
    public const double FixedFrequencyHertz = 500d;

    private const double FixedPeriodSeconds = 1d / FixedFrequencyHertz;

    private readonly ArduinoBridgePin _pin;
    private readonly ArduinoBridgeCompanion<TPinMode> _companion;
    private readonly string _boardName;
    private double _dutyCycle;
    private bool _inverted;
    private bool _state;

    internal ArduinoBridgePwmPort(
        ArduinoBridgePin pin,
        ArduinoBridgeCompanion<TPinMode> companion,
        string boardName,
        Frequency frequency,
        double dutyCycle,
        bool inverted)
        : base(pin, GetPwmChannelCore(pin, boardName))
    {
        _pin = pin;
        _companion = companion ?? throw new ArgumentNullException(nameof(companion));
        _boardName = boardName;
        ValidateFrequencyCore(frequency, boardName);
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
        set => ValidateFrequencyCore(value, _boardName);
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
                    $"{_boardName} MCU PWM period is fixed at {FixedPeriodSeconds * 1000d:0.###} ms (500 Hz) and cannot be set to {value.Seconds * 1000d:0.###} ms.");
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

    internal static void ValidateFrequencyCore(Frequency frequency, string boardName)
    {
        var hertz = frequency.Hertz;
        if (!double.IsNaN(hertz) && !double.IsInfinity(hertz) && Math.Abs(hertz - FixedFrequencyHertz) < 0.0001d)
        {
            return;
        }

        throw new PlatformNotSupportedException(
            $"{boardName} MCU PWM frequency is fixed at {FixedFrequencyHertz:0} Hz by the device tree; requested {hertz:0.###} Hz cannot be generated.");
    }

    internal static IPwmChannelInfo GetPwmChannelCore(ArduinoBridgePin pin, string boardName)
    {
        var channel = pin.SupportedChannels?.OfType<IPwmChannelInfo>().FirstOrDefault();
        if (channel == null)
        {
            throw new ArgumentException($"Pin '{pin.Name}' does not support PWM output on the Arduino {boardName}.", nameof(pin));
        }

        return channel;
    }
}
