using Meadow.Hardware;
using System.Collections.Generic;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a Bridge-backed array of analog input ports on Arduino VENTUNO Q A0-A5 pins.
    /// </summary>
    /// <remarks>
    /// <see cref="IAnalogInputArray.Refresh"/> calls <see cref="IAnalogInputPort.Read"/> synchronously for each constituent
    /// port, so it performs one or more Bridge RPC round trips per pin and propagates <see cref="Bridge.BridgeException"/>
    /// failures without falling back to local Linux analog paths.
    /// </remarks>
    public class BridgeAnalogInputArray : ArduinoBridgeAnalogInputArray
    {
        internal BridgeAnalogInputArray(IReadOnlyList<IAnalogInputPort> ports)
            : base(ports)
        {
        }
    }
}
