using Meadow.Hardware;
using System;
using System.Collections.Generic;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Identifies a logical 40-pin HAT header pin function.
    /// </summary>
    public enum HatPinFunction
    {
        /// <summary>General-purpose digital input/output.</summary>
        Gpio,
        /// <summary>I2C data line.</summary>
        I2cSda,
        /// <summary>I2C clock line.</summary>
        I2cScl,
        /// <summary>SPI clock line.</summary>
        SpiClock,
        /// <summary>SPI controller-out/peripheral-in (MOSI) line.</summary>
        SpiMosi,
        /// <summary>SPI controller-in/peripheral-out (MISO) line.</summary>
        SpiMiso,
        /// <summary>SPI chip-select line.</summary>
        SpiChipSelect,
        /// <summary>UART transmit line.</summary>
        UartTx,
        /// <summary>UART receive line.</summary>
        UartRx
    }

    /// <summary>
    /// Describes the verified 40-pin HAT header state for the Arduino VENTUNO Q.
    /// </summary>
    /// <remarks>
    /// The 40-pin HAT header pin-to-gpiochip/device-node mapping has not been verified on hardware, so no
    /// guessed pin offsets or bus nodes are exposed. Header pins 8, 10, 11, and 36 conflict with the
    /// onboard Bluetooth UART and must never be configured simultaneously with Bluetooth use. All HAT
    /// resource requests fail explicitly until the mapping is verified.
    /// </remarks>
    public static class HatHeader
    {
        /// <summary>
        /// The number of pins on the 40-pin HAT header.
        /// </summary>
        public const int PinCount = 40;

        /// <summary>
        /// Gets a value indicating whether the HAT header pin mapping has been verified and can be exposed.
        /// Currently always <c>false</c>.
        /// </summary>
        public static bool MappingVerified => false;

        /// <summary>
        /// Gets the 40-pin HAT header pins that conflict with the onboard Bluetooth UART.
        /// </summary>
        public static IReadOnlyList<int> BluetoothUartConflictPins { get; } = Array.AsReadOnly(new[] { 8, 10, 11, 36 });

        /// <summary>
        /// Attempts to resolve a verified Linux gpiod pin for the specified 40-pin HAT header pin.
        /// </summary>
        /// <param name="pinNumber">The 1-based HAT header pin number (1..40).</param>
        /// <param name="pin">Receives the verified pin when available; otherwise <c>null</c>.</param>
        /// <returns><c>true</c> when a verified pin is available; otherwise <c>false</c>.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="pinNumber"/> is outside 1..40.</exception>
        public static bool TryGetPin(int pinNumber, out IPin? pin)
        {
            ValidatePinNumber(pinNumber);
            pin = null;
            return false;
        }

        /// <summary>
        /// Validates whether the requested function may be used on a 40-pin HAT header pin.
        /// </summary>
        /// <param name="pinNumber">The 1-based HAT header pin number (1..40).</param>
        /// <param name="function">The requested pin function.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="pinNumber"/> is outside 1..40 or <paramref name="function"/> is undefined.</exception>
        /// <exception cref="PlatformNotSupportedException">Thrown for Bluetooth-conflicting pins or any unverified HAT pin mapping.</exception>
        public static void ValidateFunction(int pinNumber, HatPinFunction function)
        {
            ValidatePinNumber(pinNumber);
            if (!Enum.IsDefined(typeof(HatPinFunction), function))
            {
                throw new ArgumentOutOfRangeException(nameof(function), function, "Unknown 40-pin HAT header pin function.");
            }

            if (IsBluetoothConflictPin(pinNumber))
            {
                throw new PlatformNotSupportedException(
                    $"40-pin HAT header pin {pinNumber} conflicts with the onboard Bluetooth UART on Arduino VENTUNO Q " +
                    "(Bluetooth UART conflict pins are 8, 10, 11, and 36). Configuring this pin as " +
                    $"'{function}' while Bluetooth is active is not permitted, and the board does not expose a verified " +
                    "Linux pin/bus mapping for the 40-pin HAT header.");
            }

            throw new PlatformNotSupportedException(
                $"40-pin HAT header pin {pinNumber} ({function}) is not available on the Arduino VENTUNO Q: the complete " +
                "HAT pin-to-gpiochip/device-node mapping has not been verified. No guessed gpiod offsets or Linux bus nodes " +
                "are exposed; see the platform documentation for open hardware-verification items.");
        }

        /// <summary>
        /// Determines whether a 40-pin HAT header pin conflicts with the onboard Bluetooth UART.
        /// </summary>
        /// <param name="pinNumber">The 1-based HAT header pin number (1..40).</param>
        /// <returns><c>true</c> when the pin is one of 8, 10, 11, or 36; otherwise <c>false</c>.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="pinNumber"/> is outside 1..40.</exception>
        public static bool IsBluetoothConflictPin(int pinNumber)
        {
            ValidatePinNumber(pinNumber);
            return pinNumber == 8 || pinNumber == 10 || pinNumber == 11 || pinNumber == 36;
        }

        /// <summary>
        /// Parses a HAT header pin alias such as <c>HAT8</c>, <c>HAT_8</c>, or <c>HAT-36</c>.
        /// </summary>
        internal static bool TryParseHatPinName(string pinName, out int pinNumber)
        {
            pinNumber = 0;
            if (string.IsNullOrWhiteSpace(pinName))
            {
                return false;
            }

            var trimmed = pinName.Trim();
            if (!trimmed.StartsWith("HAT", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var remainder = trimmed.Substring(3);
            if (remainder.Length == 0)
            {
                return false;
            }

            if (remainder[0] == '_' || remainder[0] == '-' || remainder[0] == ' ')
            {
                remainder = remainder.Substring(1);
            }

            if (remainder.Length == 0)
            {
                return false;
            }

            for (var i = 0; i < remainder.Length; i++)
            {
                if (remainder[i] < '0' || remainder[i] > '9')
                {
                    return false;
                }
            }

            return int.TryParse(remainder, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out pinNumber);
        }

        private static void ValidatePinNumber(int pinNumber)
        {
            if (pinNumber < 1 || pinNumber > PinCount)
            {
                throw new ArgumentOutOfRangeException(nameof(pinNumber), pinNumber, $"40-pin HAT header pin number must be in the range 1..{PinCount}.");
            }
        }
    }
}
