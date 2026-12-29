using Meadow.Bridge;
using Meadow.Hardware;
using System;

namespace Meadow;

/// <summary>
/// Provides the shared Bridge-backed I2C bus behavior for Arduino companion platforms.
/// </summary>
/// <typeparam name="TPinMode">The board-specific enum type used for digital pin modes.</typeparam>
public abstract class ArduinoBridgeI2cBus<TPinMode> : II2cBus, IDisposable
    where TPinMode : struct, Enum
{
    private readonly ArduinoBridgeCompanion<TPinMode> _companion;
    private readonly string _boardName;
    private readonly int _busNumber;
    private I2cBusSpeed _busSpeed;
    private volatile bool _disposed;

    internal ArduinoBridgeI2cBus(
        ArduinoBridgeCompanion<TPinMode> companion,
        string boardName,
        string supportedBusDescription,
        int busNumber,
        I2cBusSpeed busSpeed)
    {
        _companion = companion ?? throw new ArgumentNullException(nameof(companion));
        _boardName = boardName;
        if (busNumber < 0 || busNumber > 2)
        {
            throw new PlatformNotSupportedException(
                $"{boardName} companion supports {supportedBusDescription} only; requested bus {busNumber}.");
        }

        ValidateBusSpeedCore(busSpeed, boardName);
        _busNumber = busNumber;
        _companion.I2cConfigure(_busNumber, (int)busSpeed);
        _busSpeed = busSpeed;
    }

    /// <summary>
    /// Gets the bridge logical I2C bus number.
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
            ValidateBusSpeedCore(value, _boardName);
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
                $"Arduino {_boardName} companion returned {received.Length} I2C bytes for a {readBuffer.Length}-byte read on bus {_busNumber}.");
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
                $"Arduino {_boardName} companion reported {written} I2C bytes written for a {writeBuffer.Length}-byte write on bus {_busNumber}.");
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
                $"Arduino {_boardName} companion returned {received.Length} I2C bytes for a {readBuffer.Length}-byte exchange read on bus {_busNumber}.");
        }

        received.AsSpan().CopyTo(readBuffer);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _disposed = true;
    }

    internal static void ValidateBusSpeedCore(I2cBusSpeed busSpeed, string boardName)
    {
        if (busSpeed != I2cBusSpeed.Standard
            && busSpeed != I2cBusSpeed.Fast
            && busSpeed != I2cBusSpeed.FastPlus)
        {
            throw new ArgumentOutOfRangeException(
                nameof(busSpeed),
                busSpeed,
                $"{boardName} MCU I2C supports Standard (100 kHz), Fast (400 kHz), and FastPlus (1 MHz) only; Zephyr Wire.setClock falls back to 100 kHz for other values.");
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(GetType().Name);
        }
    }
}
