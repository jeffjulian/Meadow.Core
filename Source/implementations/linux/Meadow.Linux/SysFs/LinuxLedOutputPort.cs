using Meadow.Hardware;
using System;
using System.IO;
using System.Text;

namespace Meadow;

/// <summary>
/// Represents a digital output port for a Linux LED class device under /sys/class/leds.
/// </summary>
public class LinuxLedOutputPort : DigitalOutputPortBase
{
    private const string DefaultLedsRoot = "/sys/class/leds";
    private readonly string _ledClassName;
    private readonly string _brightnessPath;
    private readonly string _triggerPath;

    /// <summary>
    /// Initializes a new instance of the <see cref="LinuxLedOutputPort"/> class.
    /// </summary>
    /// <param name="pin">The pin associated with the port.</param>
    /// <param name="ledClassName">The Linux LED class name. Must be a single safe path segment.</param>
    /// <param name="initialState">Metadata for the <see cref="DigitalOutputPortBase.InitialState"/> property only; the constructor does not write to sysfs. Set <see cref="State"/> to apply a brightness value.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="ledClassName"/> is not a single safe path segment.</exception>
    public LinuxLedOutputPort(IPin pin, string ledClassName, bool initialState)
        : this(pin, ledClassName, initialState, DefaultLedsRoot)
    {
    }

    internal LinuxLedOutputPort(IPin pin, string ledClassName, bool initialState, string ledsRoot)
        : base(pin, new DigitalChannelInfo(
            pin.Name,
            inputCapable: false,
            outputCapable: true,
            interruptCapable: false,
            pullDownCapable: false,
            pullUpCapable: false), initialState, OutputType.PushPull)
    {
        _ledClassName = LinuxLedPin.ValidateLedClassName(ledClassName);

        if (string.IsNullOrWhiteSpace(ledsRoot))
        {
            throw new ArgumentException("LEDs root path must not be null or whitespace.", nameof(ledsRoot));
        }

        _brightnessPath = Path.Combine(ledsRoot, _ledClassName, "brightness");
        _triggerPath = Path.Combine(ledsRoot, _ledClassName, "trigger");
    }

    /// <summary>
    /// Gets the sysfs brightness file path used by this port.
    /// </summary>
    internal string BrightnessPath => _brightnessPath;

    /// <summary>
    /// Gets the sysfs trigger file path used by this port.
    /// </summary>
    internal string TriggerPath => _triggerPath;

    /// <summary>
    /// Gets the validated Linux LED class name used by this port.
    /// </summary>
    internal string LedClassName => _ledClassName;

    /// <inheritdoc/>
    public override bool State
    {
        get
        {
            try
            {
                var value = File.ReadAllText(_brightnessPath).Trim();
                return value != "0";
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new UnauthorizedAccessException(
                    $"Not authorized to read '{_brightnessPath}'. Ensure the current user has read permission on the brightness file. On Arduino UNO Q, membership in the 'gpiod' group is required.",
                    ex);
            }
            catch (FileNotFoundException ex)
            {
                throw new FileNotFoundException(
                    $"LED '{_ledClassName}' was not found at '{_brightnessPath}'. Verify the Linux LED class name exists.",
                    _brightnessPath,
                    ex);
            }
            catch (DirectoryNotFoundException ex)
            {
                throw new FileNotFoundException(
                    $"LED '{_ledClassName}' was not found at '{_brightnessPath}'. Verify the Linux LED class name exists.",
                    _brightnessPath,
                    ex);
            }
        }
        set
        {
            try
            {
                // Open the existing sysfs file rather than creating/truncating one so a missing
                // brightness node fails instead of silently creating a regular file.
                using var stream = new FileStream(_brightnessPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                var bytes = Encoding.ASCII.GetBytes(value ? "1" : "0");
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new UnauthorizedAccessException(
                    $"Not authorized to write to '{_brightnessPath}'. Ensure the current user has write permission on the brightness file. On Arduino UNO Q, membership in the 'gpiod' group is required.",
                    ex);
            }
            catch (FileNotFoundException ex)
            {
                throw new FileNotFoundException(
                    $"LED '{_ledClassName}' was not found at '{_brightnessPath}'. Verify the Linux LED class name exists.",
                    _brightnessPath,
                    ex);
            }
            catch (DirectoryNotFoundException ex)
            {
                throw new FileNotFoundException(
                    $"LED '{_ledClassName}' was not found at '{_brightnessPath}'. Verify the Linux LED class name exists.",
                    _brightnessPath,
                    ex);
            }
        }
    }
}
