using Meadow.Hardware;

namespace Meadow;

public partial class RaspberryPi
{
    /// <summary>
    /// Represents a digital output port for an LED on the Raspberry Pi.
    /// </summary>
    public class LedOutputPort : LinuxLedOutputPort
    {
        internal LedOutputPort(IPin pin, bool initialState)
            : base(pin, pin is LinuxLedPin ledPin ? ledPin.LedClassName : pin.Name, initialState)
        {
        }
    }
}
