using Meadow.Hardware;
using System.Collections.Generic;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents an onboard LED pin on the Arduino VENTUNO Q Linux MPU.
    /// </summary>
    public class LedPin : LinuxLedPin
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="LedPin"/> class.
        /// </summary>
        /// <param name="controller">The pin controller associated with this pin.</param>
        /// <param name="name">The name of the pin.</param>
        /// <param name="key">The key associated with this pin.</param>
        /// <param name="ledClassName">The Linux LED class name (a single safe sysfs path segment).</param>
        /// <param name="supportedChannels">The list of supported channels for this pin.</param>
        internal LedPin(IPinController? controller, string name, object key, string ledClassName, IList<IChannelInfo>? supportedChannels)
            : base(controller, name, key, ledClassName, supportedChannels)
        {
        }

        /// <inheritdoc/>
        public override IDigitalOutputPort CreateOutputPort(bool initialState)
        {
            return new ArduinoVentunoQ.LedOutputPort(this, LedClassName, initialState);
        }
    }
}
