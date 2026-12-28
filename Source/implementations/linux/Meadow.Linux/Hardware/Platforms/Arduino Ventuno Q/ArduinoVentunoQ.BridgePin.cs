using Meadow.Hardware;
using System.Collections.Generic;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a logical Arduino VENTUNO Q R3 header pin exposed through the Arduino Bridge companion sketch.
    /// </summary>
    /// <remarks>
    /// Bridge pins are never backed by Linux gpiod or sysfs; all operations are forwarded to the STM32H5F5 MCU
    /// through the Arduino Router socket and companion sketch. Pin objects are only exposed through
    /// <see cref="Meadow.Pinouts.ArduinoVentunoQPinout.AllPins"/> after Bridge probing succeeds.
    /// </remarks>
    public class BridgePin : Pin
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="BridgePin"/> class.
        /// </summary>
        /// <param name="controller">The pin controller associated with this pin.</param>
        /// <param name="name">The logical Arduino pin name (for example <c>D13</c> or <c>A0</c>).</param>
        /// <param name="key">The key associated with the pin.</param>
        /// <param name="logicalPin">The logical Arduino MCU pin number (0..21; A0..A5 are 14..19).</param>
        /// <param name="supportedChannels">The channels supported by this pin.</param>
        internal BridgePin(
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
        public bool IsAnalogCapable => ArduinoVentunoQBridgePinInfo.IsAnalogCapable(LogicalPin);

        /// <summary>
        /// Gets a value indicating whether this pin supports MCU PWM output on the verified VENTUNO Q header
        /// channels (D3, D5, D6, D9, and D11).
        /// </summary>
        public bool IsPwmCapable => ArduinoVentunoQBridgePinInfo.IsPwmCapable(LogicalPin);
    }
}

/// <summary>
/// Internal hardware facts shared by the Arduino VENTUNO Q Bridge pinout and port creation logic.
/// </summary>
internal static class ArduinoVentunoQBridgePinInfo
{
    internal const int MaxDigitalPin = 21;
    internal const int FirstAnalogPin = 14;
    internal const int LastAnalogPin = 19;
    internal const int AnalogResolutionBits = 12;

    internal static bool IsDigitalPin(int logicalPin) => logicalPin >= 0 && logicalPin <= MaxDigitalPin;

    internal static bool IsAnalogCapable(int logicalPin) => logicalPin >= FirstAnalogPin && logicalPin <= LastAnalogPin;

    internal static bool IsPwmCapable(int logicalPin)
    {
        // Verified VENTUNO Q variant overlay: D3 (pwm3 ch4 PB1), D5 (pwm3 ch2 PB5),
        // D6 (pwm8 ch4 PB2 complementary), D9 (pwm4 ch2 PB7), D11 (pwm12 ch2 PB15).
        // The official table also lists D10, but the overlay has no D10 PWM channel and
        // pwm-pin-gpios instead lists PC6/PG2 (also MCU LED pins). D10 is rejected explicitly.
        return logicalPin switch
        {
            3 or 5 or 6 or 9 or 11 => true,
            _ => false
        };
    }

    internal static bool IsSpi0Clock(int logicalPin) => logicalPin == 13;
    internal static bool IsSpi0Mosi(int logicalPin) => logicalPin == 11;
    internal static bool IsSpi0Miso(int logicalPin) => logicalPin == 12;
    internal static bool IsSpi0ChipSelect(int logicalPin) => logicalPin == 10;

    // Verified VENTUNO Q variant: D20/PH11 is Wire SCL and D21/PH12 is Wire SDA.
    internal static bool IsI2c0Clock(int logicalPin) => logicalPin == 20;
    internal static bool IsI2c0Data(int logicalPin) => logicalPin == 21;

    internal static string GetAnalogChannelName(int logicalPin) => $"A{logicalPin - FirstAnalogPin}";
}
