using Meadow.Bridge;
using Meadow.Hardware;
using Meadow.Logging;
using Meadow.Units;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a Bridge-backed analog input port for an STM32H5F5-owned Arduino VENTUNO Q A0-A5 pin.
    /// </summary>
    /// <remarks>
    /// The MCU sketch configures the ADC to the verified VENTUNO Q 12-bit resolution. Each <see cref="Read"/> call performs
    /// one synchronous <c>meadow/ventunoq/v1/analog/read</c> RPC round trip per sample and scales the raw
    /// 12-bit reading against <see cref="AnalogInputPortBase.ReferenceVoltage"/>. RPC failures propagate
    /// as <see cref="BridgeException"/> subtypes and never fall back to Linux IIO/GPIO.
    /// </remarks>
    public class BridgeAnalogInputPort : AnalogInputPortBase
    {
        private static readonly TimeSpan DefaultUpdateInterval = TimeSpan.FromSeconds(1);

        private readonly BridgePin _pin;
        private readonly ArduinoVentunoQCompanion _companion;
        private readonly object _samplingLock = new();
        private CancellationTokenSource? _samplingCancellation;
        private Task? _samplingTask;
        private long _samplingGeneration;
        private long _updateIntervalTicks = DefaultUpdateInterval.Ticks;
        private int _isSampling;
        private Voltage? _previousVoltage;

        internal BridgeAnalogInputPort(
            BridgePin pin,
            ArduinoVentunoQCompanion companion,
            int sampleCount,
            TimeSpan sampleInterval,
            Voltage referenceVoltage)
            : base(pin, GetAnalogChannel(pin), sampleCount, sampleInterval, referenceVoltage)
        {
            _pin = pin;
            _companion = companion;
            UpdateInterval = DefaultUpdateInterval;
        }

        /// <summary>
        /// Gets a value indicating whether continuous sampling is currently active.
        /// </summary>
        public bool IsSampling => Volatile.Read(ref _isSampling) == 1;

        /// <inheritdoc/>
        public override Task<Voltage> Read()
        {
            return ReadAsync(CancellationToken.None);
        }

        private async Task<Voltage> ReadAsync(CancellationToken cancellationToken)
        {
            var maxRaw = (1 << Channel.Precision) - 1;

            for (var i = 0; i < SampleCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var raw = await _companion.AnalogReadAsync(_pin.LogicalPin, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (raw < 0 || raw > maxRaw)
                {
                    throw new BridgeProtocolException(
                        $"Arduino VENTUNO Q companion returned an out-of-range {Channel.Precision}-bit analog value {raw} for pin '{_pin.Name}' (expected 0..{maxRaw}).");
                }

                var voltage = new Voltage(ConvertReadingToVoltage(raw));
                lock (BufferSyncRoot)
                {
                    VoltageSampleBuffer[i] = voltage;
                }

                if (i < SampleCount - 1 && SampleInterval > TimeSpan.Zero)
                {
                    await Task.Delay(SampleInterval, cancellationToken).ConfigureAwait(false);
                }
            }

            return Voltage;
        }

        /// <inheritdoc/>
        public override void StartUpdating(TimeSpan? updateInterval = null)
        {
            lock (_samplingLock)
            {
                if (IsSampling)
                {
                    return;
                }

                if (updateInterval.HasValue)
                {
                    if (updateInterval.Value <= TimeSpan.Zero)
                    {
                        throw new ArgumentOutOfRangeException(nameof(updateInterval), updateInterval.Value, "Update interval must be greater than zero.");
                    }

                    UpdateInterval = updateInterval.Value;
                    Volatile.Write(ref _updateIntervalTicks, updateInterval.Value.Ticks);
                }

                var previousTask = _samplingTask;
                var cts = new CancellationTokenSource();
                var generation = ++_samplingGeneration;
                _samplingCancellation = cts;
                Volatile.Write(ref _isSampling, 1);
                _samplingTask = Task.Run(() => SamplingLoopAsync(generation, cts, previousTask));
            }
        }

        /// <inheritdoc/>
        public override void StopUpdating()
        {
            CancellationTokenSource? cts;
            lock (_samplingLock)
            {
                cts = _samplingCancellation;
                _samplingCancellation = null;
                Volatile.Write(ref _isSampling, 0);
            }

            if (cts != null)
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // The sampling loop already exited and disposed its own token source.
                }
            }
        }

        private async Task SamplingLoopAsync(long generation, CancellationTokenSource cts, Task? previousTask)
        {
            var cancellationToken = cts.Token;
            try
            {
                if (previousTask != null)
                {
                    try
                    {
                        await previousTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception)
                    {
                        // A previous loop failure must not prevent a restart.
                    }
                }

                while (!cancellationToken.IsCancellationRequested)
                {
                    Voltage newVoltage;
                    try
                    {
                        newVoltage = await ReadAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        Resolver.Services.Get<Logger>()?.Warn(
                            $"Bridge analog sampling for pin '{_pin.Name}' stopped after an error: {ex.Message}");
                        break;
                    }

                    var result = new ChangeResult<Voltage>(newVoltage, _previousVoltage);
                    _previousVoltage = newVoltage;
                    RaiseChangedAndNotify(result);

                    var updateInterval = TimeSpan.FromTicks(Volatile.Read(ref _updateIntervalTicks));
                    await Task.Delay(updateInterval, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                var isLatestGeneration = false;
                lock (_samplingLock)
                {
                    if (_samplingGeneration == generation)
                    {
                        if (ReferenceEquals(_samplingCancellation, cts))
                        {
                            _samplingCancellation = null;
                        }

                        Volatile.Write(ref _isSampling, 0);
                        isLatestGeneration = true;
                    }
                }

                cts.Dispose();

                if (isLatestGeneration)
                {
                    foreach (var observer in Observers.ToArray())
                    {
                        observer.OnCompleted();
                    }
                }
            }
        }

        private static IAnalogChannelInfo GetAnalogChannel(BridgePin pin)
        {
            var channel = pin.SupportedChannels?.OfType<IAnalogChannelInfo>().FirstOrDefault();
            if (channel == null)
            {
                throw new ArgumentException($"Pin '{pin.Name}' does not support analog input on the Arduino VENTUNO Q.", nameof(pin));
            }

            return channel;
        }
    }
}
