using Meadow.Hardware;
using System.Linq;

namespace Meadow;

/// <summary>
/// Provides shared platform OS services for Arduino Linux MPU boards.
/// </summary>
internal abstract class ArduinoPlatformOS : LinuxPlatformOS
{
    /// <summary>
    /// Gets a value indicating whether the supplied serial port path is reserved by the board's
    /// Arduino Router / Bridge transport and must not be opened directly.
    /// </summary>
    /// <param name="systemName">The serial port system name or device path.</param>
    /// <returns><c>true</c> when the port is reserved; otherwise <c>false</c>.</returns>
    protected abstract bool IsReservedSerialPort(string? systemName);

    /// <inheritdoc/>
    public override SerialPortName[] GetSerialPortNames()
    {
        return base.GetSerialPortNames()
            .Where(port => !IsReservedSerialPort(port.SystemName))
            .ToArray();
    }
}
