using Meadow.Bridge;
using Meadow.Hardware;

namespace Meadow;

public partial class ArduinoUnoQ
{
    /// <summary>
    /// Represents a Bridge-backed I2C bus hosted by the STM32U585 MCU on the Arduino UNO Q.
    /// </summary>
    /// <remarks>
    /// Bus <c>0</c> is the header I2C bus (<c>Wire</c>, D20 SDA / D21 SCL), bus <c>1</c> is the Qwiic bus
    /// (<c>Wire1</c>), and bus <c>2</c> is the optional third controller (<c>Wire2</c>) when compiled in the
    /// sketch. Each read, write, or exchange is a synchronous Bridge RPC sequence; transfers larger than 64 bytes
    /// are split into multiple calls by <see cref="ArduinoUnoQCompanion"/>. The companion sketch supports
    /// Standard (100 kHz), Fast (400 kHz), and FastPlus (1 MHz) clocks; Zephyr's <c>Wire.setClock</c> falls back
    /// to 100 kHz for other values, so other speeds are rejected here. RPC failures propagate as
    /// <see cref="BridgeException"/> subtypes and never fall back to Linux i2c-dev.
    /// </remarks>
    public class BridgeI2cBus : ArduinoBridgeI2cBus<ArduinoUnoQPinMode>
    {
        private const string BoardName = "UNO Q";
        private const string SupportedBusDescription = "I2C bus 0 (header D20/D21), bus 1 (Qwiic), and bus 2 (Wire2)";

        internal BridgeI2cBus(ArduinoUnoQCompanion companion, int busNumber, I2cBusSpeed busSpeed)
            : base(companion, BoardName, SupportedBusDescription, busNumber, busSpeed)
        {
        }

        internal static void ValidateBusSpeed(I2cBusSpeed busSpeed)
        {
            ValidateBusSpeedCore(busSpeed, BoardName);
        }
    }
}
