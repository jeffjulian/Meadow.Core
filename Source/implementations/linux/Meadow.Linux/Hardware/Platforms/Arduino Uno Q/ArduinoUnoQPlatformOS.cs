using Meadow.Hardware;
using System.Linq;

namespace Meadow;

/// <summary>
/// Provides platform OS services for the Arduino UNO Q Linux MPU.
/// </summary>
internal sealed class ArduinoUnoQPlatformOS : LinuxPlatformOS
{
    /// <inheritdoc/>
    public override SerialPortName[] GetSerialPortNames()
    {
        return base.GetSerialPortNames()
            .Where(port => !ArduinoUnoQ.IsReservedSerialPort(port.SystemName))
            .ToArray();
    }
}
