using Meadow;
using Meadow.Bridge;
using Meadow.Hardware;
using Meadow.Units;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoVentunoQAnalogHardeningTests
{
    private const string ValidCompatible = "arduino,monza";

    private static ArduinoVentunoQ CreatePlatform(ArduinoVentunoQCompanion companion)
    {
        return new ArduinoVentunoQ(ValidCompatible, "Arduino Ventuno Q", () => companion);
    }

    private static ArduinoRouterClient CreateClient(MockBridgeEndpoint endpoint, TimeSpan? timeout = null)
    {
        return new ArduinoRouterClient(
            _ => ValueTask.FromResult<IBridgeTransport>(endpoint.CreateClientTransport()),
            timeout ?? TimeSpan.FromSeconds(5));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > end)
            {
                throw new TimeoutException("Condition was not met within the expected time.");
            }

            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private static ArduinoVentunoQ.BridgeAnalogInputPort CreateAnalogPort(
        ArduinoVentunoQCompanion companion,
        int sampleCount = 1,
        TimeSpan? sampleInterval = null)
    {
        var platform = CreatePlatform(companion);
        platform.Initialize(MeadowPlatform.EmbeddedLinux);
        var port = platform.CreateAnalogInputPort(
            platform.GetPin("A0"),
            sampleCount,
            sampleInterval ?? TimeSpan.Zero,
            new Voltage(3.3d, Voltage.UnitType.Volts));
        return Assert.IsType<ArduinoVentunoQ.BridgeAnalogInputPort>(port);
    }

    [Fact]
    public async Task Start_Stop_Reports_IsSampling_And_Completes_Observers()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var analogCalls = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            if (method == ArduinoVentunoQCompanion.InfoMethod)
            {
                return Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion);
            }

            if (method == ArduinoVentunoQCompanion.AnalogReadMethod)
            {
                Interlocked.Increment(ref analogCalls);
                return Task.FromResult<object?>(4095);
            }

            return Task.FromResult<object?>(null);
        });

        await using var client = CreateClient(endpoint);
        var port = CreateAnalogPort(new ArduinoVentunoQCompanion(client));
        var observer = new RecordingObserver();
        using var subscription = port.Subscribe(observer);

        Assert.False(port.IsSampling);

        port.StartUpdating(TimeSpan.FromMilliseconds(20));
        Assert.True(port.IsSampling);

        await WaitUntilAsync(() => observer.NextCount >= 1, TimeSpan.FromSeconds(2));
        Assert.True(Volatile.Read(ref analogCalls) >= 1);

        port.StopUpdating();
        Assert.False(port.IsSampling);

        await WaitUntilAsync(() => observer.CompletedCount == 1, TimeSpan.FromSeconds(2));
        var callsAfterStop = Volatile.Read(ref analogCalls);
        await Task.Delay(100);
        Assert.Equal(callsAfterStop, Volatile.Read(ref analogCalls));
        Assert.Equal(1, observer.CompletedCount);
    }

    [Fact]
    public async Task StopUpdating_Cancels_InFlight_Sampling_Rpc_Promptly()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var readStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRead = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            if (method == ArduinoVentunoQCompanion.InfoMethod)
            {
                return Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion);
            }

            if (method == ArduinoVentunoQCompanion.AnalogReadMethod)
            {
                readStarted.TrySetResult(true);
                return releaseRead.Task;
            }

            return Task.FromResult<object?>(null);
        });

        await using var client = CreateClient(endpoint);
        var port = CreateAnalogPort(new ArduinoVentunoQCompanion(client));
        var observer = new RecordingObserver();
        using var subscription = port.Subscribe(observer);

        try
        {
            port.StartUpdating(TimeSpan.FromMilliseconds(20));
            await readStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

            port.StopUpdating();
            Assert.False(port.IsSampling);

            await WaitUntilAsync(() => observer.CompletedCount == 1, TimeSpan.FromSeconds(2));
        }
        finally
        {
            releaseRead.TrySetResult(4095);
        }
    }

    [Fact]
    public async Task StopUpdating_Cancels_InFlight_Sample_Interval_Delay()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var analogCalls = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            if (method == ArduinoVentunoQCompanion.InfoMethod)
            {
                return Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion);
            }

            if (method == ArduinoVentunoQCompanion.AnalogReadMethod)
            {
                Interlocked.Increment(ref analogCalls);
                return Task.FromResult<object?>(4095);
            }

            return Task.FromResult<object?>(null);
        });

        await using var client = CreateClient(endpoint);
        var port = CreateAnalogPort(
            new ArduinoVentunoQCompanion(client),
            sampleCount: 2,
            sampleInterval: TimeSpan.FromSeconds(10));
        var observer = new RecordingObserver();
        using var subscription = port.Subscribe(observer);

        port.StartUpdating(TimeSpan.FromMilliseconds(20));
        await WaitUntilAsync(() => Volatile.Read(ref analogCalls) >= 1, TimeSpan.FromSeconds(2));
        await Task.Delay(100);

        port.StopUpdating();
        Assert.False(port.IsSampling);

        await WaitUntilAsync(() => observer.CompletedCount == 1, TimeSpan.FromSeconds(2));
        Assert.Equal(1, Volatile.Read(ref analogCalls));
    }

    [Fact]
    public async Task Stop_Then_Immediate_Restart_Waits_For_Old_Loop_And_Preserves_New_State()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var analogCalls = 0;
        var activeReads = 0;
        var maxActiveReads = 0;
        var concurrencyLock = new object();
        endpoint.StartAutoResponder(async (id, method, parameters) =>
        {
            if (method == ArduinoVentunoQCompanion.InfoMethod)
            {
                return ArduinoVentunoQCompanion.ProtocolVersion;
            }

            if (method == ArduinoVentunoQCompanion.AnalogReadMethod)
            {
                Interlocked.Increment(ref analogCalls);
                lock (concurrencyLock)
                {
                    activeReads++;
                    if (activeReads > maxActiveReads)
                    {
                        maxActiveReads = activeReads;
                    }
                }

                try
                {
                    await Task.Delay(20).ConfigureAwait(false);
                    return 4095;
                }
                finally
                {
                    lock (concurrencyLock)
                    {
                        activeReads--;
                    }
                }
            }

            return null;
        });

        await using var client = CreateClient(endpoint);
        var port = CreateAnalogPort(new ArduinoVentunoQCompanion(client));

        var firstNextEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstNext = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockFirst = 1;
        var observer = new RecordingObserver(_ =>
        {
            if (Interlocked.Exchange(ref blockFirst, 0) == 1)
            {
                firstNextEntered.TrySetResult(true);
                releaseFirstNext.Task.Wait(TimeSpan.FromSeconds(5));
            }
        });
        using var subscription = port.Subscribe(observer);

        port.StartUpdating(TimeSpan.FromMilliseconds(20));
        await firstNextEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        port.StopUpdating();
        Assert.False(port.IsSampling);

        var callsBeforeRestart = Volatile.Read(ref analogCalls);
        port.StartUpdating(TimeSpan.FromMilliseconds(20));
        Assert.True(port.IsSampling);

        await Task.Delay(150);
        Assert.Equal(callsBeforeRestart, Volatile.Read(ref analogCalls));
        Assert.Equal(0, observer.CompletedCount);

        releaseFirstNext.TrySetResult(true);

        await WaitUntilAsync(() => Volatile.Read(ref analogCalls) > callsBeforeRestart, TimeSpan.FromSeconds(2));
        await WaitUntilAsync(() => observer.NextCount >= 2, TimeSpan.FromSeconds(2));

        Assert.True(port.IsSampling);
        Assert.Equal(0, observer.CompletedCount);
        Assert.Equal(1, Volatile.Read(ref maxActiveReads));

        port.StopUpdating();
        Assert.False(port.IsSampling);

        await WaitUntilAsync(() => observer.CompletedCount == 1, TimeSpan.FromSeconds(2));
        await Task.Delay(50);
        Assert.Equal(1, observer.CompletedCount);
        Assert.Equal(0, Volatile.Read(ref activeReads));
    }

    private sealed class RecordingObserver : IObserver<IChangeResult<Voltage>>
    {
        private readonly Action<IChangeResult<Voltage>>? _onNext;
        private int _nextCount;
        private int _completedCount;
        private Exception? _error;

        public RecordingObserver(Action<IChangeResult<Voltage>>? onNext = null)
        {
            _onNext = onNext;
        }

        public int NextCount => Volatile.Read(ref _nextCount);

        public int CompletedCount => Volatile.Read(ref _completedCount);

        public Exception? Error => Volatile.Read(ref _error);

        public void OnNext(IChangeResult<Voltage> value)
        {
            Interlocked.Increment(ref _nextCount);
            _onNext?.Invoke(value);
        }

        public void OnError(Exception error)
        {
            Volatile.Write(ref _error, error);
        }

        public void OnCompleted()
        {
            Interlocked.Increment(ref _completedCount);
        }
    }
}
