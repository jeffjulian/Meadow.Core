using Meadow.Hardware;
using System.Collections.Generic;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents one channel of the four active-low MCU-owned RGB LEDs on the Arduino VENTUNO Q.
    /// </summary>
    /// <remarks>
    /// These LEDs are driven by the STM32H5F5 MCU through the companion sketch; they are not Linux
    /// LED class devices and never fall back to sysfs/gpiod. Logical state <c>true</c> illuminates the
    /// channel by driving the pin low (active-low). Exact physical group/color ordering and brightness
    /// capability remain hardware-verification items.
    /// </remarks>
    public class McLedPin : Pin
    {
        internal McLedPin(
            IPinController? controller,
            string name,
            object key,
            int ledIndex,
            int channel,
            IList<IChannelInfo>? supportedChannels)
            : base(controller, name, key, supportedChannels)
        {
            LedIndex = ledIndex;
            Channel = channel;
        }

        /// <summary>
        /// Gets the zero-based LED group index (0..3, corresponding to LED1..LED4).
        /// </summary>
        public int LedIndex { get; }

        /// <summary>
        /// Gets the color channel index: 0 = red, 1 = green, 2 = blue.
        /// </summary>
        public int Channel { get; }

        /// <summary>
        /// Gets a value indicating whether the physical MCU LED channel is active-low.
        /// </summary>
        public bool ActiveLow => true;

        /// <summary>
        /// Gets the color name for this channel (<c>Red</c>, <c>Green</c>, or <c>Blue</c>).
        /// </summary>
        public string Color => Channel switch
        {
            0 => "Red",
            1 => "Green",
            2 => "Blue",
            _ => "Unknown"
        };
    }
}
