using Meadow.Hardware;
using System;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// The verified Linux GPIO controller name for the VENTUNO Q user button.
    /// </summary>
    internal const string UserButtonGpioChip = "gpiochip2";

    /// <summary>
    /// The verified Linux GPIO line offset for the VENTUNO Q user button.
    /// </summary>
    internal const int UserButtonGpioOffset = 79;

    /// <summary>
    /// Represents the Linux-owned user button pin on the Arduino VENTUNO Q (<c>gpiochip2</c>, line 79).
    /// </summary>
    /// <remarks>
    /// The device-tree <c>/gpio-keys/vertical-button</c> node describes <c>gpiochip2</c> line 79 as
    /// <c>Home Key</c> (<c>linux,code 0x66</c>) with the active-low flag, 60 ms debounce, and wakeup enabled.
    /// The kernel <c>gpio-keys</c> driver currently claims the line, so libgpiod requests report the line as
    /// busy. Physical press/release, edge, and debounce behavior remain hardware-verification items;
    /// interrupts are explicitly unsupported until verified.
    /// </remarks>
    public class UserButtonPin : GpiodPin
    {
        internal UserButtonPin(
            IPinController? controller,
            string name,
            object key,
            string chip,
            int offset,
            System.Collections.Generic.IList<IChannelInfo>? supportedChannels)
            : base(controller, name, key, chip, offset, supportedChannels)
        {
        }
    }

    /// <summary>
    /// Represents a Linux gpiod digital input port for the VENTUNO Q user button.
    /// </summary>
    /// <remarks>
    /// The port lazily requests <c>gpiochip2</c> line 79 (<c>Home Key</c>) through injected or lazily
    /// created libgpiod infrastructure without initializing the general Linux GPIO driver fields. The
    /// line is active-low per the device tree, so <see cref="State"/> reports logical state: <c>true</c>
    /// when the raw line is low (pressed) and <c>false</c> when high (released). The kernel
    /// <c>gpio-keys</c> driver currently owns the line; physical press/release behavior remains
    /// hardware-verification open.
    /// </remarks>
    public class UserButtonInputPort : DigitalInputPortBase
    {
        private readonly ILineInfo _line;
        private readonly ResistorMode _resistorMode;
        private bool _disposedLine;

        internal UserButtonInputPort(
            Gpiod driver,
            UserButtonPin pin,
            ResistorMode resistorMode)
            : base(pin, GetChannel(pin))
        {
            _resistorMode = NormalizeResistorMode(resistorMode);

            ILineInfo line;
            try
            {
                line = driver.GetLine(pin);
            }
            catch (Exception ex) when (ex is NativeException or InvalidOperationException or System.IO.IOException)
            {
                throw new PlatformNotSupportedException(
                    $"Unable to access Arduino VENTUNO Q user button on '{pin.Chip}' line {pin.Offset} through libgpiod. " +
                    "Ensure the gpiod daemon is running and the current user has access to the gpiod group/character device. " +
                    $"Detail: {ex.Message}",
                    ex);
            }

            if (line == null || line.IsInvalid)
            {
                throw new PlatformNotSupportedException(
                    $"Arduino VENTUNO Q user button line '{pin.Chip}' offset {pin.Offset} is not available. " +
                    "Verify the gpiochip2/f100000.pinctrl mapping and permissions before using the user button.");
            }

            _line = line;

            try
            {
                _line.RequestInput(MapResistorMode(_resistorMode));
            }
            catch (Exception ex) when (ex is NativeException or InvalidOperationException or System.IO.IOException)
            {
                throw new PlatformNotSupportedException(
                    $"Unable to request Arduino VENTUNO Q user button line '{pin.Chip}' offset {pin.Offset} as an input. " +
                    "The line may be in use (on the baseline image the kernel gpio-keys driver owns it as 'Home Key') " +
                    $"or inaccessible. Detail: {ex.Message}",
                    ex);
            }
        }

        /// <inheritdoc/>
        public override bool State
        {
            get
            {
                if (disposed || _disposedLine)
                {
                    throw new ObjectDisposedException(nameof(UserButtonInputPort));
                }

                // The verified device-tree consumer marks the line active-low:
                // logical true means pressed (raw line low).
                return !_line.GetValue();
            }
        }

        /// <inheritdoc/>
        public override ResistorMode Resistor
        {
            get => _resistorMode;
            set
            {
                var normalized = NormalizeResistorMode(value);
                if (normalized == _resistorMode)
                {
                    return;
                }

                throw new NotSupportedException(
                    "Changing the resistor bias on an open Arduino VENTUNO Q user button input port is not supported; " +
                    "dispose and recreate the port with the desired ResistorMode.");
            }
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposedLine)
            {
                _disposedLine = true;
                _line.Release();
            }

            base.Dispose(disposing);
        }

        internal static ResistorMode NormalizeResistorMode(ResistorMode resistorMode)
        {
            return resistorMode switch
            {
                ResistorMode.Disabled => resistorMode,
                ResistorMode.ExternalPullDown => resistorMode,
                ResistorMode.ExternalPullUp => resistorMode,
                ResistorMode.InternalPullUp => resistorMode,
                ResistorMode.InternalPullDown => resistorMode,
                _ => throw new ArgumentOutOfRangeException(nameof(resistorMode), resistorMode, "Unsupported resistor mode for the VENTUNO Q user button.")
            };
        }

        internal static GpiodLineBias MapResistorMode(ResistorMode resistorMode)
        {
            return resistorMode switch
            {
                ResistorMode.InternalPullUp => GpiodLineBias.PullUp,
                ResistorMode.InternalPullDown => GpiodLineBias.PullDown,
                _ => GpiodLineBias.Disabled
            };
        }

        private static IDigitalChannelInfo GetChannel(UserButtonPin pin)
        {
            if (pin.SupportedChannels != null)
            {
                foreach (var channel in pin.SupportedChannels)
                {
                    if (channel is IDigitalChannelInfo digital)
                    {
                        return digital;
                    }
                }
            }

            return new DigitalChannelInfo(
                pin.Name,
                inputCapable: true,
                outputCapable: false,
                interruptCapable: false,
                pullDownCapable: false,
                pullUpCapable: false);
        }
    }
}
