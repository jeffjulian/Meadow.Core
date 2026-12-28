using Meadow.Hardware;
using System;
using System.IO;

namespace Meadow;

public partial class ArduinoUnoQ
{
    /// <summary>
    /// Represents a digital output port for an onboard LED on the Arduino UNO Q Linux MPU.
    /// </summary>
    /// <remarks>
    /// Writing <c>false</c> to <see cref="State"/> is rejected with an
    /// <see cref="InvalidOperationException"/> when the kernel LED has an active trigger selected,
    /// because writing brightness <c>0</c> detaches the active kernel trigger. Clear the trigger
    /// explicitly by writing <c>none</c> to the LED's <c>trigger</c> file before turning the LED off.
    /// Writing <c>true</c> is allowed, though an active trigger may override the brightness value.
    /// </remarks>
    public class LedOutputPort : LinuxLedOutputPort
    {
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
        /// <exception cref="UnauthorizedAccessException">Thrown when setting <see cref="State"/> to <c>false</c> and the LED's <c>trigger</c> file cannot be read because the current user lacks permission.</exception>
        public override bool State
        {
            get => base.State;
            set
            {
                if (!value)
                {
                    EnsureNoActiveTrigger();
                }

                base.State = value;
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
