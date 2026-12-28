using Meadow.Bridge;
using Meadow.Hardware;
using Meadow.Units;
using System;
using System.Collections.Generic;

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
    public class BridgeSpiBus : ISpiBus
    {
        private const int HeaderSpiBusNumber = 0;

        private readonly ArduinoVentunoQCompanion _companion;
        private readonly SpiClockConfiguration _configuration;
        private SpiClockConfiguration.Mode _configuredMode;
        private int _configuredSpeedHz;
        private bool _hasConfiguration;

        internal BridgeSpiBus(ArduinoVentunoQCompanion companion, Frequency speed, SpiClockConfiguration.Mode mode)
            : this(companion, CreateConfiguration(speed, mode))
        {
        }

        internal BridgeSpiBus(ArduinoVentunoQCompanion companion, SpiClockConfiguration configuration)
        {
            _companion = companion ?? throw new ArgumentNullException(nameof(companion));
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            ApplyConfiguration();
        }

        /// <inheritdoc/>
        public Frequency[] SupportedSpeeds => new[]
        {
            new Frequency(1, Frequency.UnitType.Megahertz),
            new Frequency(2, Frequency.UnitType.Megahertz),
            new Frequency(4, Frequency.UnitType.Megahertz),
            new Frequency(8, Frequency.UnitType.Megahertz),
            new Frequency(16, Frequency.UnitType.Megahertz)
        };

        /// <inheritdoc/>
        public SpiClockConfiguration Configuration => _configuration;

        /// <inheritdoc/>
        public void Read(IDigitalOutputPort? chipSelect, Span<byte> readBuffer, ChipSelectMode csMode = ChipSelectMode.ActiveLow)
        {
            var writeBuffer = new byte[readBuffer.Length];
            Exchange(chipSelect, writeBuffer, readBuffer, csMode);
        }

        /// <inheritdoc/>
        public void Write(IDigitalOutputPort? chipSelect, Span<byte> writeBuffer, ChipSelectMode csMode = ChipSelectMode.ActiveLow)
        {
            var payload = writeBuffer.ToArray();
            WithChipSelect(chipSelect, csMode, () =>
            {
                ApplyConfiguration();
                _companion.SpiTransfer(HeaderSpiBusNumber, payload);
            });
        }

        /// <inheritdoc/>
        /// <exception cref="ArgumentException">Thrown when <paramref name="writeBuffer"/> and <paramref name="readBuffer"/> differ in length.</exception>
        public void Exchange(IDigitalOutputPort? chipSelect, Span<byte> writeBuffer, Span<byte> readBuffer, ChipSelectMode csMode = ChipSelectMode.ActiveLow)
        {
            if (writeBuffer.Length != readBuffer.Length)
            {
                throw new ArgumentException("SPI write and read buffers must have the same length for a full-duplex transfer.");
            }

            var payload = writeBuffer.ToArray();
            var expectedLength = writeBuffer.Length;
            byte[] received = Array.Empty<byte>();
            WithChipSelect(chipSelect, csMode, () =>
            {
                ApplyConfiguration();
                received = _companion.SpiTransfer(HeaderSpiBusNumber, payload);
                if (received.Length != expectedLength)
                {
                    throw new BridgeProtocolException(
                        $"Arduino VENTUNO Q companion returned {received.Length} SPI bytes for a {expectedLength}-byte transfer.");
                }
            });

            received.AsSpan().CopyTo(readBuffer);
        }

        private void ApplyConfiguration()
        {
            if (_configuration.BitsPerWord != 8)
            {
                throw new PlatformNotSupportedException(
                    $"VENTUNO Q Bridge SPI supports 8 bits per word only; requested {_configuration.BitsPerWord} bits per word.");
            }

            var speedHz = ConvertSpeedToHz(_configuration.Speed);
            var mode = _configuration.SpiMode;
            if (_hasConfiguration && _configuredMode == mode && _configuredSpeedHz == speedHz)
            {
                return;
            }

            _companion.SpiConfigure(HeaderSpiBusNumber, mode, speedHz);
            _configuredMode = mode;
            _configuredSpeedHz = speedHz;
            _hasConfiguration = true;
        }

        private static int ConvertSpeedToHz(Frequency speed)
        {
            var hertz = speed.Hertz;
            if (double.IsNaN(hertz) || double.IsInfinity(hertz) || hertz <= 0d || hertz > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(speed), speed, "SPI clock speed must be a positive value that fits in a 32-bit hertz integer.");
            }

            // The sketch accepts any positive speed; Zephyr clamps the effective clock to at least 1 MHz.
            return (int)Math.Ceiling(hertz);
        }

        internal static void ValidateMode(SpiClockConfiguration.Mode mode)
        {
            if (!Enum.IsDefined(typeof(SpiClockConfiguration.Mode), mode))
            {
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "SPI mode must be 0..3.");
            }
        }

        internal static void ValidateSpeed(Frequency speed)
        {
            var hz = speed.Hertz;
            if (double.IsNaN(hz) || double.IsInfinity(hz) || hz <= 0d)
            {
                throw new ArgumentOutOfRangeException(nameof(speed), speed, "SPI clock speed must be greater than zero.");
            }

            if (hz > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(speed), speed, "SPI clock speed must be a positive value that fits in a 32-bit hertz integer.");
            }
        }

        private static SpiClockConfiguration CreateConfiguration(Frequency speed, SpiClockConfiguration.Mode mode)
        {
            ValidateMode(mode);
            ValidateSpeed(speed);
            return new SpiClockConfiguration(speed, mode);
        }

        private static void WithChipSelect(IDigitalOutputPort? chipSelect, ChipSelectMode csMode, Action action)
        {
            if (chipSelect == null)
            {
                action();
                return;
            }

            var activeState = csMode != ChipSelectMode.ActiveLow;
            chipSelect.State = activeState;
            try
            {
                action();
            }
            finally
            {
                chipSelect.State = !activeState;
            }
        }
    }
}
