using Meadow.Hardware;
using System;
using System.Collections.Generic;

namespace Meadow;

/// <summary>
/// Provides the shared Bridge-backed analog input array behavior for Arduino companion platforms.
/// </summary>
/// <remarks>
/// <see cref="Refresh"/> calls <see cref="IAnalogInputPort.Read"/> synchronously for each constituent
/// port, so it performs one or more Bridge RPC round trips per pin and propagates
/// <see cref="Bridge.BridgeException"/> failures without falling back to local Linux analog paths.
/// </remarks>
public abstract class ArduinoBridgeAnalogInputArray : IAnalogInputArray
{
    private readonly IAnalogInputPort[] _ports;
    private readonly double[] _currentValues;

    internal ArduinoBridgeAnalogInputArray(IReadOnlyList<IAnalogInputPort> ports)
    {
        if (ports == null)
        {
            throw new ArgumentNullException(nameof(ports));
        }

        _ports = new IAnalogInputPort[ports.Count];
        _currentValues = new double[ports.Count];

        for (var i = 0; i < ports.Count; i++)
        {
            _ports[i] = ports[i] ?? throw new ArgumentException("Analog input ports must not contain null entries.", nameof(ports));
        }
    }

    /// <inheritdoc/>
    public double[] CurrentValues => _currentValues;

    /// <inheritdoc/>
    public void Refresh()
    {
        for (var i = 0; i < _ports.Length; i++)
        {
            _currentValues[i] = _ports[i].Read().GetAwaiter().GetResult().Volts;
        }
    }
}
