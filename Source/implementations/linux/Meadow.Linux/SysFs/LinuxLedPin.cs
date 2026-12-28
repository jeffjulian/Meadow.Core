using Meadow.Hardware;
using System;
using System.Collections.Generic;
using System.IO;

namespace Meadow;

/// <summary>
/// Represents a Linux LED class device exposed through sysfs (for example, /sys/class/leds/example-led).
/// </summary>
public class LinuxLedPin : Pin
{
    /// <summary>
    /// Gets the Linux LED class name used to address the device under /sys/class/leds.
    /// </summary>
    public string LedClassName { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="LinuxLedPin"/> class.
    /// </summary>
    /// <param name="controller">The pin controller associated with this pin.</param>
    /// <param name="name">The name of the pin.</param>
    /// <param name="key">The key associated with this pin.</param>
    /// <param name="ledClassName">The Linux LED class name. Must be a single safe path segment.</param>
    /// <param name="supportedChannels">The list of supported channels for this pin.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="ledClassName"/> is not a single safe path segment.</exception>
    public LinuxLedPin(IPinController? controller, string name, object key, string ledClassName, IList<IChannelInfo>? supportedChannels = null)
        : base(controller, name, key, supportedChannels)
    {
        LedClassName = ValidateLedClassName(ledClassName);
    }

    /// <summary>
    /// Creates a digital output port that controls this LED through the Linux LED class sysfs interface.
    /// </summary>
    /// <param name="initialState">The initial state of the port.</param>
    /// <returns>A digital output port backed by the Linux LED class.</returns>
    public virtual IDigitalOutputPort CreateOutputPort(bool initialState)
    {
        return new LinuxLedOutputPort(this, LedClassName, initialState);
    }

    internal static string ValidateLedClassName(string? ledClassName)
    {
        if (string.IsNullOrWhiteSpace(ledClassName))
        {
            throw new ArgumentException("LED class name must not be null or whitespace.", nameof(ledClassName));
        }

        if (ledClassName == "."
            || ledClassName == ".."
            || ledClassName.IndexOf('/') >= 0
            || ledClassName.IndexOf('\\') >= 0
            || ledClassName.IndexOf('\0') >= 0
            || Path.IsPathRooted(ledClassName))
        {
            throw new ArgumentException(
                $"LED class name '{ledClassName}' is not a single safe path segment under /sys/class/leds.",
                nameof(ledClassName));
        }

        return ledClassName;
    }
}
