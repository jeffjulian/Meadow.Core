using Meadow.Bridge;
using Meadow.Hardware;
using System;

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
    public class BridgeI2cBus : II2cBus, IDisposable
    {
        private readonly ArduinoVentunoQCompanion _companion;
        private readonly int _busNumber;
        private I2cBusSpeed _busSpeed;
        private volatile bool _disposed;

        internal BridgeI2cBus(ArduinoVentunoQCompanion companion, int busNumber, I2cBusSpeed busSpeed)
        {
            _companion = companion ?? throw new ArgumentNullException(nameof(companion));
            if (busNumber < 0 || busNumber > 2)
            {
                throw new PlatformNotSupportedException(
                    $"VENTUNO Q companion supports I2C bus 0 (header Wire / i2c4, D20 SCL / D21 SDA), bus 1 (Qwiic Wire1 / i2c3), and bus 2 (Wire2 / i2c2) only; requested bus {busNumber}.");
            }

            ValidateBusSpeed(busSpeed);
            _busNumber = busNumber;
            _companion.I2cConfigure(_busNumber, (int)busSpeed);
            _busSpeed = busSpeed;
        }

        /// <summary>
        /// Gets the bridge logical I2C bus number (0 = header Wire/i2c4, 1 = Qwiic Wire1/i2c3, 2 = Wire2/i2c2).
        /// </summary>
        public int BusNumber => _busNumber;

        /// <inheritdoc/>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when setting a speed other than Standard, Fast, or FastPlus.</exception>
        public I2cBusSpeed BusSpeed
        {
            get => _busSpeed;
            set
            {
                ThrowIfDisposed();
                ValidateBusSpeed(value);
                _companion.I2cConfigure(_busNumber, (int)value);
                _busSpeed = value;
            }
        }

        /// <inheritdoc/>
        public void Read(byte peripheralAddress, Span<byte> readBuffer)
        {
            ThrowIfDisposed();
            var received = _companion.I2cRead(_busNumber, peripheralAddress, readBuffer.Length);
            if (received.Length != readBuffer.Length)
            {
                throw new BridgeProtocolException(
                    $"Arduino VENTUNO Q companion returned {received.Length} I2C bytes for a {readBuffer.Length}-byte read on bus {_busNumber}.");
            }

            received.AsSpan().CopyTo(readBuffer);
        }

        /// <inheritdoc/>
        public void Write(byte peripheralAddress, Span<byte> writeBuffer)
        {
            ThrowIfDisposed();
            var written = _companion.I2cWrite(_busNumber, peripheralAddress, writeBuffer.ToArray());
            if (written != writeBuffer.Length)
            {
                throw new BridgeProtocolException(
                    $"Arduino VENTUNO Q companion reported {written} I2C bytes written for a {writeBuffer.Length}-byte write on bus {_busNumber}.");
            }
        }

        /// <inheritdoc/>
        public void Exchange(byte peripheralAddress, Span<byte> writeBuffer, Span<byte> readBuffer)
        {
            ThrowIfDisposed();
            var received = _companion.I2cExchange(_busNumber, peripheralAddress, writeBuffer.ToArray(), readBuffer.Length);
            if (received.Length != readBuffer.Length)
            {
                throw new BridgeProtocolException(
                    $"Arduino VENTUNO Q companion returned {received.Length} I2C bytes for a {readBuffer.Length}-byte exchange read on bus {_busNumber}.");
            }

            received.AsSpan().CopyTo(readBuffer);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            _disposed = true;
        }

        internal static void ValidateBusSpeed(I2cBusSpeed busSpeed)
        {
            if (busSpeed != I2cBusSpeed.Standard
                && busSpeed != I2cBusSpeed.Fast
                && busSpeed != I2cBusSpeed.FastPlus)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(busSpeed),
                    busSpeed,
                    "VENTUNO Q MCU I2C supports Standard (100 kHz), Fast (400 kHz), and FastPlus (1 MHz) only; Zephyr Wire.setClock falls back to 100 kHz for other values.");
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(BridgeI2cBus));
            }
        }
    }
}
