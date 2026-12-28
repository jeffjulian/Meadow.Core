using Meadow.Hardware;
using System;
using System.IO;
using System.Text;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a digital output port for an onboard LED channel on the Arduino VENTUNO Q Linux MPU.
    /// </summary>
    /// <remarks>
    /// VENTUNO Q Linux LED channels are driven by a PCA9635 controller and expose
    /// <c>max_brightness=255</c>. Because Meadow's digital output contract is boolean, <c>true</c> writes
    /// brightness <c>255</c> (full on) and <c>false</c> writes <c>0</c> (off). Writing <c>false</c> is
    /// rejected with an <see cref="InvalidOperationException"/> when the kernel LED has an active trigger
    /// selected, because writing brightness <c>0</c> detaches the active kernel trigger. Clear the trigger
    /// explicitly by writing <c>none</c> to the LED's <c>trigger</c> file before turning the LED off.
    /// Writing <c>true</c> is allowed, though an active trigger may override the brightness value.
    /// </remarks>
    public class LedOutputPort : LinuxLedOutputPort
    {
        private const string FullBrightness = "255";

        internal LedOutputPort(IPin pin, string ledClassName, bool initialState)
            : base(pin, ledClassName, initialState)
        {
        }

        internal LedOutputPort(IPin pin, string ledClassName, bool initialState, string ledsRoot)
            : base(pin, ledClassName, initialState, ledsRoot)
        {
        }

        /// <inheritdoc/>
        /// <exception cref="InvalidOperationException">Thrown when setting <see cref="State"/> to <c>false</c> while the LED's <c>trigger</c> file has an active selected trigger other than <c>none</c>; writing brightness <c>0</c> would detach the kernel trigger.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when setting <see cref="State"/> or reading it and the LED's sysfs files cannot be accessed because the current user lacks permission.</exception>
        public override bool State
        {
            get => base.State;
            set
            {
                if (!value)
                {
                    EnsureNoActiveTrigger();
                }

                WriteBrightness(value ? FullBrightness : "0");
            }
        }

        private void WriteBrightness(string value)
        {
            try
            {
                // Open the existing sysfs file rather than creating/truncating one so a missing
                // brightness node fails instead of silently creating a regular file.
                using var stream = new FileStream(BrightnessPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                var bytes = Encoding.ASCII.GetBytes(value);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new UnauthorizedAccessException(
                    $"Not authorized to write to '{BrightnessPath}'. Ensure the current user has write permission on the brightness file. " +
                    "On Arduino VENTUNO Q, the brightness file is owned by root:gpiod with mode 0664; membership in the 'gpiod' group is required.",
                    ex);
            }
            catch (FileNotFoundException ex)
            {
                throw new FileNotFoundException(
                    $"LED '{LedClassName}' was not found at '{BrightnessPath}'. Verify the Linux LED class name exists.",
                    BrightnessPath,
                    ex);
            }
            catch (DirectoryNotFoundException ex)
            {
                throw new FileNotFoundException(
                    $"LED '{LedClassName}' was not found at '{BrightnessPath}'. Verify the Linux LED class name exists.",
                    BrightnessPath,
                    ex);
            }
        }

        private void EnsureNoActiveTrigger()
        {
            string contents;
            try
            {
                contents = File.ReadAllText(TriggerPath);
            }
            catch (FileNotFoundException)
            {
                // Without a trigger node, preserve the normal brightness write behavior.
                return;
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new UnauthorizedAccessException(
                    $"Not authorized to read '{TriggerPath}'. Cannot verify whether LED '{LedClassName}' has an active kernel trigger before writing brightness 0.",
                    ex);
            }

            var activeTrigger = ParseSelectedTrigger(contents);
            if (activeTrigger == null || string.Equals(activeTrigger, "none", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            throw new InvalidOperationException(
                $"LED '{LedClassName}' has active kernel trigger '{activeTrigger}' in '{TriggerPath}'. " +
                "Writing brightness 0 would detach the kernel trigger. Clear the trigger explicitly by writing " +
                $"'none' to '{TriggerPath}' before setting State to false.");
        }

        private static string? ParseSelectedTrigger(string contents)
        {
            var open = contents.IndexOf('[');
            if (open < 0)
            {
                return null;
            }

            var close = contents.IndexOf(']', open + 1);
            if (close < 0)
            {
                return null;
            }

            var selected = contents.Substring(open + 1, close - open - 1).Trim();
            return selected.Length == 0 ? null : selected;
        }
    }
}
