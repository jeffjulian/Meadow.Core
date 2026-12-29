using Meadow.Bridge;
using Meadow.Hardware;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a Bridge-backed I2C bus hosted by the STM32H5F5 MCU on the Arduino VENTUNO Q.
    /// </summary>
    /// <remarks>
    /// Bus <c>0</c> is the header I2C bus (<c>Wire</c> / i2c4, D20 SCL / D21 SDA), bus <c>1</c> is the Qwiic bus
    /// (<c>Wire1</c> / i2c3), and bus <c>2</c> is the third controller (<c>Wire2</c> / i2c2, PF1 SCL / PF0 SDA).
    /// Each read, write, or exchange is a synchronous Bridge RPC sequence; transfers larger than 64 bytes
    /// are split into multiple calls by <see cref="ArduinoVentunoQCompanion"/>. The companion sketch supports
    /// Standard (100 kHz), Fast (400 kHz), and FastPlus (1 MHz) clocks; Zephyr's <c>Wire.setClock</c> falls back
    /// to 100 kHz for other values, so other speeds are rejected here. RPC failures propagate as
    /// <see cref="BridgeException"/> subtypes and never fall back to Linux i2c-dev.
    /// </remarks>
    public class BridgeI2cBus : ArduinoBridgeI2cBus<ArduinoVentunoQPinMode>
    {
        private const string BoardName = "VENTUNO Q";
        private const string SupportedBusDescription = "I2C bus 0 (header Wire / i2c4, D20 SCL / D21 SDA), bus 1 (Qwiic Wire1 / i2c3), and bus 2 (Wire2 / i2c2)";

        internal BridgeI2cBus(ArduinoVentunoQCompanion companion, int busNumber, I2cBusSpeed busSpeed)
            : base(companion, BoardName, SupportedBusDescription, busNumber, busSpeed)
        {
        }

        internal static void ValidateBusSpeed(I2cBusSpeed busSpeed)
        {
            ValidateBusSpeedCore(busSpeed, BoardName);
        }
    }
}
