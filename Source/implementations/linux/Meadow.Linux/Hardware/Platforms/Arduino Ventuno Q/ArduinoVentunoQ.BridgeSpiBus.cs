using Meadow.Bridge;
using Meadow.Hardware;
using Meadow.Units;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a Bridge-backed SPI bus for the STM32H5F5-owned Arduino VENTUNO Q header SPI (bus 0, SPI/spi2, D10-D13).
    /// </summary>
    /// <remarks>
    /// The companion sketch exposes only header SPI bus 0 (SCK D13, MOSI D11, MISO D12, SS D10) using 8-bit
    /// transfers. Each transfer is a synchronous full-duplex <c>meadow/ventunoq/v1/spi/transfer</c> RPC sequence;
    /// payloads larger than 64 bytes are automatically split into multiple RPC calls by the companion wrapper.
    /// The sketch configures the bus through <c>spi/configure</c> before transfers. Zephyr clamps the effective
    /// clock to at least 1 MHz and does not report hardware SPI errors from <c>SPI.transfer</c>. RPC failures
    /// propagate as <see cref="BridgeException"/> subtypes and never fall back to Linux spidev.
    /// </remarks>
    public class BridgeSpiBus : ArduinoBridgeSpiBus<ArduinoVentunoQPinMode>
    {
        private const string BoardName = "VENTUNO Q";

        internal BridgeSpiBus(ArduinoVentunoQCompanion companion, Frequency speed, SpiClockConfiguration.Mode mode)
            : this(companion, CreateConfiguration(speed, mode))
        {
        }

        internal BridgeSpiBus(ArduinoVentunoQCompanion companion, SpiClockConfiguration configuration)
            : base(companion, BoardName, configuration)
        {
        }
    }
}
