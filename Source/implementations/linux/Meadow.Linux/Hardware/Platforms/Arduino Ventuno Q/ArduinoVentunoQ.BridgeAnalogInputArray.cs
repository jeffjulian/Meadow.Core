using Meadow.Hardware;
using System;
using System.Collections.Generic;
using System.Threading;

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
    public class BridgeAnalogInputArray : ArduinoBridgeAnalogInputArray, IDisposable
    {
        private readonly IReadOnlyList<IAnalogInputPort> _ports;
        private int _disposed;

        internal BridgeAnalogInputArray(IReadOnlyList<IAnalogInputPort> ports)
            : base(ports)
        {
            _ports = ports;
        }

        /// <summary>
        /// Disposes the constituent analog input ports and releases their pin-conflict reservations.
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            foreach (var port in _ports)
            {
                (port as IDisposable)?.Dispose();
            }
        }
    }
}
