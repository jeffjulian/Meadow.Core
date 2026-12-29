using Meadow.Hardware;

namespace Meadow;

public partial class ArduinoUnoQ
{
    /// <summary>
    /// Represents a digital output port for an onboard LED on the Arduino UNO Q Linux MPU.
    /// </summary>
    /// <remarks>
    /// Writing <c>false</c> to <see cref="ArduinoLedOutputPort.State"/> is rejected with an
    /// <see cref="System.InvalidOperationException"/> when the kernel LED has an active trigger selected,
    /// because writing brightness <c>0</c> detaches the active kernel trigger. Clear the trigger
    /// explicitly by writing <c>none</c> to the LED's <c>trigger</c> file before turning the LED off.
    /// Writing <c>true</c> is allowed, though an active trigger may override the brightness value.
    /// </remarks>
    public class LedOutputPort : ArduinoLedOutputPort
    {
        internal LedOutputPort(IPin pin, string ledClassName, bool initialState)
            : base(pin, ledClassName, initialState)
        {
        }

        internal LedOutputPort(IPin pin, string ledClassName, bool initialState, string ledsRoot)
            : base(pin, ledClassName, initialState, ledsRoot)
        {
        }
    }
}
