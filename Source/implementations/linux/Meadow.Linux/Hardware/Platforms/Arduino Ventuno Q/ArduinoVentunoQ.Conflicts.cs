using Meadow.Hardware;
using System;
using System.Collections.Generic;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    private void ThrowIfDacConflict(BridgePin pin, string operation)
    {
        lock (_pinUsageLock)
        {
            if (_dacReservations.TryGetValue(pin.LogicalPin, out var count) && count > 0)
            {
                throw new InvalidOperationException(
                    $"Pin '{pin.Name}' (logical pin {pin.LogicalPin}) is currently in use as a DAC output; " +
                    $"{operation} cannot use the same pin while the DAC port is active. Dispose the active DAC port first.");
            }
        }
    }

    private void ThrowIfAnalogInputConflict(BridgePin pin, string operation)
    {
        lock (_pinUsageLock)
        {
            if (_analogInputReservations.TryGetValue(pin.LogicalPin, out var count) && count > 0)
            {
                throw new InvalidOperationException(
                    $"Pin '{pin.Name}' (logical pin {pin.LogicalPin}) is currently in use as an analog input; " +
                    $"{operation} cannot use the same pin while an analog input port is active. Dispose the active analog input port first.");
            }
        }
    }

    private void ReserveAnalogInputPin(BridgePin pin)
    {
        lock (_pinUsageLock)
        {
            if (_dacReservations.TryGetValue(pin.LogicalPin, out var dacCount) && dacCount > 0)
            {
                throw new InvalidOperationException(
                    $"Pin '{pin.Name}' (logical pin {pin.LogicalPin}) is currently in use as a DAC output; " +
                    "analog input cannot use the same pin while the DAC port is active. Dispose the active DAC port first.");
            }

            _analogInputReservations.TryGetValue(pin.LogicalPin, out var count);
            _analogInputReservations[pin.LogicalPin] = count + 1;
        }
    }

    private void ReleaseAnalogInputPin(int logicalPin)
    {
        lock (_pinUsageLock)
        {
            if (_analogInputReservations.TryGetValue(logicalPin, out var count))
            {
                if (count <= 1)
                {
                    _analogInputReservations.Remove(logicalPin);
                }
                else
                {
                    _analogInputReservations[logicalPin] = count - 1;
                }
            }
        }
    }

    private void ReserveDacPin(BridgePin pin)
    {
        lock (_pinUsageLock)
        {
            if (_analogInputReservations.TryGetValue(pin.LogicalPin, out var analogCount) && analogCount > 0)
            {
                throw new InvalidOperationException(
                    $"Pin '{pin.Name}' (logical pin {pin.LogicalPin}) is currently in use as an analog input; " +
                    "analog output cannot use the same pin while an analog input port is active. Dispose the active analog input port first.");
            }

            if (_dacReservations.TryGetValue(pin.LogicalPin, out var dacCount) && dacCount > 0)
            {
                throw new InvalidOperationException(
                    $"Pin '{pin.Name}' (logical pin {pin.LogicalPin}) already has an active DAC output port. " +
                    "Dispose the existing DAC output port before creating another one on the same pin.");
            }

            _dacReservations[pin.LogicalPin] = 1;
        }
    }

    private void ReleaseDacPin(int logicalPin)
    {
        lock (_pinUsageLock)
        {
            _dacReservations.Remove(logicalPin);
        }
    }

    private void ThrowIfMcuUartConflictForGpio(BridgePin pin, string operation)
    {
        if (!IsMcuUartGpioPin(pin.LogicalPin))
        {
            return;
        }

        lock (_pinUsageLock)
        {
            if (_mcuUartSessionActive)
            {
                throw new PlatformNotSupportedException(
                    $"Pin '{pin.Name}' shares the STM32H5F5 MCU Serial1 UART (D0/D1) and cannot be used for {operation} " +
                    "while an MCU UART session is open. Close or dispose the Bridge UART port first.");
            }
        }
    }

    private void ReserveUartGpioPin(BridgePin pin, string operation)
    {
        if (!IsMcuUartGpioPin(pin.LogicalPin))
        {
            return;
        }

        lock (_pinUsageLock)
        {
            if (_mcuUartSessionActive)
            {
                throw new PlatformNotSupportedException(
                    $"Pin '{pin.Name}' shares the STM32H5F5 MCU Serial1 UART (D0/D1) and cannot be used for {operation} " +
                    "while an MCU UART session is open. Close or dispose the Bridge UART port first.");
            }

            _uartGpioReservations.TryGetValue(pin.LogicalPin, out var count);
            _uartGpioReservations[pin.LogicalPin] = count + 1;
        }
    }

    private void ReleaseUartGpioPin(int logicalPin)
    {
        lock (_pinUsageLock)
        {
            if (_uartGpioReservations.TryGetValue(logicalPin, out var count))
            {
                if (count <= 1)
                {
                    _uartGpioReservations.Remove(logicalPin);
                }
                else
                {
                    _uartGpioReservations[logicalPin] = count - 1;
                }
            }
        }
    }

    private void ThrowIfMcuUartConflictForPort()
    {
        lock (_pinUsageLock)
        {
            if (_mcuUartSessionActive)
            {
                throw new InvalidOperationException(
                    "An MCU Serial1 UART session is already open on the Arduino VENTUNO Q. " +
                    "Close or dispose the existing Bridge UART port before opening another MCU UART session.");
            }

            if ((_uartGpioReservations.TryGetValue(0, out var d0Count) && d0Count > 0) ||
                (_uartGpioReservations.TryGetValue(1, out var d1Count) && d1Count > 0))
            {
                throw new PlatformNotSupportedException(
                    "The STM32H5F5 MCU Serial1 UART (D0/D1) cannot be opened while D0 or D1 is in use as an MCU GPIO pin. " +
                    "Dispose the active D0/D1 digital port first; no /dev/tty* fallback is used.");
            }
        }
    }

    private void AcquireMcuUartSession()
    {
        lock (_pinUsageLock)
        {
            if (_mcuUartSessionActive)
            {
                throw new InvalidOperationException(
                    "An MCU Serial1 UART session is already open on the Arduino VENTUNO Q. " +
                    "Close or dispose the existing Bridge UART port before opening another MCU UART session.");
            }

            if ((_uartGpioReservations.TryGetValue(0, out var d0Count) && d0Count > 0) ||
                (_uartGpioReservations.TryGetValue(1, out var d1Count) && d1Count > 0))
            {
                throw new PlatformNotSupportedException(
                    "The STM32H5F5 MCU Serial1 UART (D0/D1) cannot be opened while D0 or D1 is in use as an MCU GPIO pin. " +
                    "Dispose the active D0/D1 digital port first; no /dev/tty* fallback is used.");
            }

            _mcuUartSessionActive = true;
        }
    }

    private void ReleaseMcuUartSession()
    {
        lock (_pinUsageLock)
        {
            _mcuUartSessionActive = false;
        }
    }

    private Gpiod GetUserButtonGpiod()
    {
        lock (_userButtonGpiodLock)
        {
            if (_userButtonGpiod != null)
            {
                return _userButtonGpiod;
            }

            Gpiod? gpiod;
            try
            {
                gpiod = _userButtonGpiodFactory != null
                    ? _userButtonGpiodFactory()
                    : Gpiod.GetGpiod(Resolver.Log);
            }
            catch (Exception ex) when (ex is DllNotFoundException or TypeInitializationException or BadImageFormatException)
            {
                throw new PlatformNotSupportedException(
                    "Unable to initialize libgpiod for the Arduino VENTUNO Q user button ('gpiochip2' line 79). " +
                    $"Ensure a compatible libgpiod shared library is installed. Detail: {ex.Message}",
                    ex);
            }

            if (gpiod == null)
            {
                throw new PlatformNotSupportedException(
                    "Unable to access the Arduino VENTUNO Q user button ('gpiochip2' line 79): libgpiod is not available. " +
                    "Ensure a compatible libgpiod package is installed and the gpiod daemon/permissions allow line access. " +
                    "The general Linux GPIO driver fields are not initialized and no sysfs fallback is used.");
            }

            _userButtonGpiod = gpiod;
            return gpiod;
        }
    }
}
