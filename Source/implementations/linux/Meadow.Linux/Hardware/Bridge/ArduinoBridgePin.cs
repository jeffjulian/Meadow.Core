using Meadow.Hardware;
using System.Collections.Generic;

namespace Meadow;

/// <summary>
/// Represents a logical Arduino header pin exposed through an Arduino Bridge companion sketch.
/// </summary>
/// <remarks>
/// Bridge pins are never backed by Linux gpiod or sysfs; all operations are forwarded to the board MCU
/// through the Arduino Router socket and companion sketch.
/// </remarks>
public abstract class ArduinoBridgePin : Pin
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ArduinoBridgePin"/> class.
    /// </summary>
    /// <param name="controller">The pin controller associated with this pin.</param>
    /// <param name="name">The logical Arduino pin name (for example <c>D13</c> or <c>A0</c>).</param>
    /// <param name="key">The key associated with the pin.</param>
    /// <param name="logicalPin">The logical Arduino MCU pin number (0..21; A0..A5 are 14..19).</param>
    /// <param name="supportedChannels">The channels supported by this pin.</param>
    protected ArduinoBridgePin(
        IPinController? controller,
        string name,
        object key,
        int logicalPin,
        IList<IChannelInfo>? supportedChannels)
        : base(controller, name, key, supportedChannels)
    {
        LogicalPin = logicalPin;
    }

    /// <summary>
    /// Gets the logical Arduino MCU pin number (0..21). A0..A5 map to 14..19.
    /// </summary>
    public int LogicalPin { get; }

    /// <summary>
    /// Gets a value indicating whether this pin can be used as an analog input (A0..A5, logical pins 14..19).
    /// </summary>
    public abstract bool IsAnalogCapable { get; }

    /// <summary>
    /// Gets a value indicating whether this pin supports MCU PWM output.
    /// </summary>
    public abstract bool IsPwmCapable { get; }
}
