using Meadow;
using Meadow.Hardware;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoVentunoQV2SocketCanTests
{
    private const string ValidCompatible = "arduino,monza";

    private static ArduinoVentunoQ.SocketCanBus CreateBus(
        ISocketCanSocket socket,
        CanBitrate bitrate = CanBitrate.Can_500kbps,
        int busNumber = 0)
    {
        return new ArduinoVentunoQ.SocketCanBus(socket, busNumber, bitrate);
    }

    private static ArduinoVentunoQ CreateCanPlatform(Func<ISocketCanTransport> factory)
    {
        return new ArduinoVentunoQ(ValidCompatible, "Arduino Ventuno Q", null, null, factory);
    }

    private static List<ICanFrame> Drain(ArduinoVentunoQ.SocketCanBus bus)
    {
        var frames = new List<ICanFrame>();
        ICanFrame? frame;
        while ((frame = bus.ReadFrame()) != null)
        {
            frames.Add(frame);
        }

        return frames;
    }

    private static async Task<T> WaitWithTimeout<T>(Task<T> task)
    {
        var completed = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(task, completed);
        return await task;
    }

    private sealed class ForeignCanFrame : ICanFrame
    {
    }

    [Fact]
    public void SocketCanBus_Constructor_Validates_Arguments_And_CanFd_Support()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new ArduinoVentunoQ.SocketCanBus(null!, 0, CanBitrate.Can_500kbps));

        var classicSocket = new FakeSocketCanSocket();
        var negative = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ArduinoVentunoQ.SocketCanBus(classicSocket, -1, CanBitrate.Can_500kbps));
        Assert.Equal("busNumber", negative.ParamName);

        var undefined = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ArduinoVentunoQ.SocketCanBus(classicSocket, 0, (CanBitrate)1234));
        Assert.Equal("bitrate", undefined.ParamName);

        var unsupportedFd = Assert.Throws<PlatformNotSupportedException>(() =>
            new ArduinoVentunoQ.SocketCanBus(classicSocket, 0, CanBitrate.Can_FD));
        Assert.Contains("CAN-FD", unsupportedFd.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("can0", unsupportedFd.Message, StringComparison.Ordinal);
        Assert.False(classicSocket.IsFdEnabled);
        Assert.Empty(classicSocket.FdChanges);
        Assert.Equal(0, classicSocket.DisposeCallCount);

        var fdSocket = new FakeSocketCanSocket("can2", supportsFd: true);
        using var bus = new ArduinoVentunoQ.SocketCanBus(fdSocket, 2, CanBitrate.Can_FD);
        Assert.Equal(2, bus.BusNumber);
        Assert.Equal("can2", bus.InterfaceName);
        Assert.Equal(CanBitrate.Can_FD, bus.BitRate);
        Assert.False(bus.IsDisposed);
        Assert.True(fdSocket.IsFdEnabled);
        Assert.Equal(new[] { true }, fdSocket.FdChanges.ToArray());
    }

    [Fact]
    public void SocketCanBus_BitRate_Validates_Values_And_Toggles_CanFd()
    {
        var fake = new FakeSocketCanSocket(supportsFd: true);
        using (var bus = CreateBus(fake, CanBitrate.Can_500kbps))
        {
            Assert.False(fake.IsFdEnabled);
            Assert.Empty(fake.FdChanges);

            bus.BitRate = CanBitrate.Can_500kbps;
            Assert.Empty(fake.FdChanges);

            var undefined = Assert.Throws<ArgumentOutOfRangeException>(() => bus.BitRate = (CanBitrate)1234);
            Assert.Equal("value", undefined.ParamName);
            Assert.Empty(fake.FdChanges);

            bus.BitRate = CanBitrate.Can_FD;
            Assert.Equal(CanBitrate.Can_FD, bus.BitRate);
            Assert.True(fake.IsFdEnabled);
            Assert.Equal(new[] { true }, fake.FdChanges.ToArray());

            bus.BitRate = CanBitrate.Can_FD;
            Assert.Equal(new[] { true }, fake.FdChanges.ToArray());

            bus.BitRate = CanBitrate.Can_250kbps;
            Assert.Equal(CanBitrate.Can_250kbps, bus.BitRate);
            Assert.False(fake.IsFdEnabled);
            Assert.Equal(new[] { true, false }, fake.FdChanges.ToArray());
        }

        var nonFdFake = new FakeSocketCanSocket(supportsFd: false);
        using (var classicBus = CreateBus(nonFdFake, CanBitrate.Can_500kbps))
        {
            var unsupported = Assert.Throws<PlatformNotSupportedException>(() => classicBus.BitRate = CanBitrate.Can_FD);
            Assert.Contains("CAN-FD", unsupported.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(CanBitrate.Can_500kbps, classicBus.BitRate);
            Assert.Empty(nonFdFake.FdChanges);
            Assert.False(nonFdFake.IsFdEnabled);
        }

        var disposedSocket = new FakeSocketCanSocket();
        var disposedBus = CreateBus(disposedSocket, CanBitrate.Can_500kbps);
        disposedBus.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _ = disposedBus.BitRate);
        Assert.Throws<ObjectDisposedException>(() => disposedBus.BitRate = CanBitrate.Can_250kbps);
    }

    [Fact]
    public void CreateCanBus_Uses_Injected_Transport_And_Propagates_Or_Wraps_Errors()
    {
        var transport = new FakeSocketCanTransport();
        var platform = CreateCanPlatform(() => transport);
        Assert.IsAssignableFrom<ICanController>(platform);

        var negativeBus = Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateCanBus(CanBitrate.Can_500kbps, -1));
        Assert.Equal("busNumber", negativeBus.ParamName);

        var undefinedBitrate = Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateCanBus((CanBitrate)1234, 0));
        Assert.Equal("bitrate", undefinedBitrate.ParamName);
        Assert.Empty(transport.OpenRequests);

        var fdSocket = new FakeSocketCanSocket("can7", supportsFd: true);
        transport.OnOpen = (busNumber, bitrate) => fdSocket;
        var bus = Assert.IsType<ArduinoVentunoQ.SocketCanBus>(
            platform.CreateCanBus(CanBitrate.Can_FD, 2));
        Assert.Equal(2, bus.BusNumber);
        Assert.Equal("can7", bus.InterfaceName);
        Assert.Equal(CanBitrate.Can_FD, bus.BitRate);
        Assert.Equal(new[] { (2, CanBitrate.Can_FD) }, transport.OpenRequests.ToArray());
        Assert.True(fdSocket.IsFdEnabled);
        bus.Dispose();

        var unsupportedPlatform = CreateCanPlatform(() => throw new PlatformNotSupportedException("no SocketCAN"));
        var original = Assert.Throws<PlatformNotSupportedException>(() =>
            unsupportedPlatform.CreateCanBus(CanBitrate.Can_500kbps, 0));
        Assert.Equal("no SocketCAN", original.Message);

        var deniedPlatform = CreateCanPlatform(() => throw new UnauthorizedAccessException("permission denied"));
        var denied = Assert.Throws<UnauthorizedAccessException>(() =>
            deniedPlatform.CreateCanBus(CanBitrate.Can_500kbps, 0));
        Assert.Equal("permission denied", denied.Message);

        var failingPlatform = CreateCanPlatform(() => throw new IOException("transport exploded"));
        var wrapped = Assert.Throws<PlatformNotSupportedException>(() =>
            failingPlatform.CreateCanBus(CanBitrate.Can_500kbps, 0));
        Assert.Contains("SocketCAN transport", wrapped.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MCU GPIO", wrapped.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("transport exploded", wrapped.Message, StringComparison.Ordinal);
        Assert.IsType<IOException>(wrapped.InnerException);

        var nullTransportPlatform = CreateCanPlatform(() => null!);
        var nullTransport = Assert.Throws<PlatformNotSupportedException>(() =>
            nullTransportPlatform.CreateCanBus(CanBitrate.Can_500kbps, 0));
        Assert.Contains("transport", nullTransport.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MCU GPIO", nullTransport.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("bit-banging", nullTransport.Message, StringComparison.OrdinalIgnoreCase);

        var nullSocketTransport = new FakeSocketCanTransport { OnOpen = (_, _) => null };
        var nullSocketPlatform = CreateCanPlatform(() => nullSocketTransport);
        var nullSocket = Assert.Throws<PlatformNotSupportedException>(() =>
            nullSocketPlatform.CreateCanBus(CanBitrate.Can_500kbps, 1));
        Assert.Contains("did not return an open socket", nullSocket.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MCU GPIO", nullSocket.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(new[] { (1, CanBitrate.Can_500kbps) }, nullSocketTransport.OpenRequests.ToArray());

        var failedConstructionSocket = new FakeSocketCanSocket("can0", supportsFd: false);
        var failedTransport = new FakeSocketCanTransport { OnOpen = (_, _) => failedConstructionSocket };
        var failedPlatform = CreateCanPlatform(() => failedTransport);
        var fdFailure = Assert.Throws<PlatformNotSupportedException>(() =>
            failedPlatform.CreateCanBus(CanBitrate.Can_FD, 0));
        Assert.Contains("CAN-FD", fdFailure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, failedConstructionSocket.DisposeCallCount);
    }

    [Fact]
    public void SocketCanBus_Writes_Standard_Extended_Data_And_Rtr_Frames()
    {
        var fake = new FakeSocketCanSocket(supportsFd: true);
        using var bus = CreateBus(fake, CanBitrate.Can_500kbps);

        bus.WriteFrame(new StandardDataFrame { ID = 0x123, Payload = new byte[] { 1, 2, 3 } });
        bus.WriteFrame(new ExtendedDataFrame { ID = 0x1234567, Payload = new byte[] { 4, 5 } });
        bus.WriteFrame(new StandardRtrFrame { ID = 0x222, Payload = new byte[] { 1, 2 } });
        bus.WriteFrame(new ExtendedRtrFrame { ID = 0x123456, Payload = new byte[] { 3 } });
        bus.WriteFrame(new RemoteTransferRequestFrame { ID = 0x7FF, Payload = Array.Empty<byte>() });
        bus.WriteFrame(new RemoteTransferRequestFrame { ID = 0x800, Payload = new byte[] { 7 } });
        bus.WriteFrame(new StandardDataFrame { ID = 0, Payload = Array.Empty<byte>() });
        bus.WriteFrame(new StandardDataFrame { ID = 0x7FF, Payload = new byte[] { 8 } });
        bus.WriteFrame(new ExtendedDataFrame { ID = 0x800, Payload = new byte[] { 9 } });
        bus.WriteFrame(new ExtendedDataFrame { ID = 0x1FFFFFFF, Payload = new byte[] { 10 } });

        var written = fake.WrittenFrames;
        Assert.Equal(10, written.Count);

        Assert.Equal(0x123, written[0].Id);
        Assert.Equal(new byte[] { 1, 2, 3 }, written[0].Payload);
        Assert.False(written[0].IsExtended);
        Assert.False(written[0].IsRemote);
        Assert.False(written[0].IsError);
        Assert.False(written[0].IsFd);

        Assert.Equal(0x1234567, written[1].Id);
        Assert.Equal(new byte[] { 4, 5 }, written[1].Payload);
        Assert.True(written[1].IsExtended);
        Assert.False(written[1].IsRemote);

        Assert.Equal(0x222, written[2].Id);
        Assert.Equal(new byte[] { 1, 2 }, written[2].Payload);
        Assert.False(written[2].IsExtended);
        Assert.True(written[2].IsRemote);
        Assert.False(written[2].IsFd);

        Assert.Equal(0x123456, written[3].Id);
        Assert.Equal(new byte[] { 3 }, written[3].Payload);
        Assert.True(written[3].IsExtended);
        Assert.True(written[3].IsRemote);

        Assert.Equal(0x7FF, written[4].Id);
        Assert.False(written[4].IsExtended);
        Assert.True(written[4].IsRemote);

        Assert.Equal(0x800, written[5].Id);
        Assert.Equal(new byte[] { 7 }, written[5].Payload);
        Assert.True(written[5].IsExtended);
        Assert.True(written[5].IsRemote);

        Assert.Equal(0, written[6].Id);
        Assert.Empty(written[6].Payload);
        Assert.False(written[6].IsExtended);

        Assert.Equal(0x7FF, written[7].Id);
        Assert.Equal(0x800, written[8].Id);
        Assert.True(written[8].IsExtended);
        Assert.Equal(0x1FFFFFFF, written[9].Id);
        Assert.True(written[9].IsExtended);

        fake.WriteException = new IOException("write failed");
        var writeError = Assert.Throws<IOException>(() =>
            bus.WriteFrame(new StandardDataFrame { ID = 0x10, Payload = new byte[] { 1 } }));
        Assert.Equal("write failed", writeError.Message);
        Assert.Equal(10, fake.WrittenFrames.Count);

        fake.WriteException = null;
        bus.WriteFrame(new StandardDataFrame { ID = 0x10, Payload = new byte[] { 1 } });
        Assert.Equal(11, fake.WrittenFrames.Count);
    }

    [Fact]
    public void SocketCanBus_Validates_Payload_Lengths_Identifiers_And_Unsupported_Frames()
    {
        var classicFake = new FakeSocketCanSocket(supportsFd: false);
        using var classicBus = CreateBus(classicFake, CanBitrate.Can_500kbps);

        Assert.Throws<ArgumentNullException>(() => classicBus.WriteFrame(null!));

        var classicPayload = Assert.Throws<ArgumentException>(() =>
            classicBus.WriteFrame(new StandardDataFrame { ID = 1, Payload = new byte[9] }));
        Assert.Equal("frame", classicPayload.ParamName);
        Assert.Contains("Classic CAN", classicPayload.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CAN-FD", classicPayload.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(classicFake.WrittenFrames);

        var stdLowId = Assert.Throws<ArgumentOutOfRangeException>(() =>
            classicBus.WriteFrame(new StandardDataFrame { ID = -1, Payload = new byte[1] }));
        Assert.Equal("id", stdLowId.ParamName);
        var stdHighId = Assert.Throws<ArgumentOutOfRangeException>(() =>
            classicBus.WriteFrame(new StandardDataFrame { ID = 0x800, Payload = new byte[1] }));
        Assert.Equal("id", stdHighId.ParamName);
        var extLowId = Assert.Throws<ArgumentOutOfRangeException>(() =>
            classicBus.WriteFrame(new ExtendedDataFrame { ID = -1, Payload = new byte[1] }));
        Assert.Equal("id", extLowId.ParamName);
        var extHighId = Assert.Throws<ArgumentOutOfRangeException>(() =>
            classicBus.WriteFrame(new ExtendedDataFrame { ID = 0x20000000, Payload = new byte[1] }));
        Assert.Equal("id", extHighId.ParamName);
        var stdRtrHighId = Assert.Throws<ArgumentOutOfRangeException>(() =>
            classicBus.WriteFrame(new StandardRtrFrame { ID = 0x800, Payload = new byte[1] }));
        Assert.Equal("id", stdRtrHighId.ParamName);
        var extRtrHighId = Assert.Throws<ArgumentOutOfRangeException>(() =>
            classicBus.WriteFrame(new ExtendedRtrFrame { ID = 0x20000000, Payload = new byte[1] }));
        Assert.Equal("id", extRtrHighId.ParamName);
        var rtrHighId = Assert.Throws<ArgumentOutOfRangeException>(() =>
            classicBus.WriteFrame(new RemoteTransferRequestFrame { ID = 0x20000000, Payload = new byte[1] }));
        Assert.Equal("id", rtrHighId.ParamName);

        var activeError = Assert.Throws<NotSupportedException>(() => classicBus.WriteFrame(new ActiveErrorFrame()));
        Assert.Contains("ActiveErrorFrame", activeError.Message, StringComparison.Ordinal);
        Assert.Contains("not supported", activeError.Message, StringComparison.OrdinalIgnoreCase);
        var overload = Assert.Throws<NotSupportedException>(() => classicBus.WriteFrame(new OverloadFrame()));
        Assert.Contains("OverloadFrame", overload.Message, StringComparison.Ordinal);
        var foreign = Assert.Throws<ArgumentException>(() => classicBus.WriteFrame(new ForeignCanFrame()));
        Assert.Equal("frame", foreign.ParamName);
        Assert.Contains("not a Meadow CAN frame", foreign.Message, StringComparison.OrdinalIgnoreCase);

        var fdFake = new FakeSocketCanSocket(supportsFd: true);
        using var fdBus = CreateBus(fdFake, CanBitrate.Can_FD);

        var tooLong = Assert.Throws<ArgumentException>(() =>
            fdBus.WriteFrame(new StandardDataFrame { ID = 1, Payload = new byte[65] }));
        Assert.Equal("frame", tooLong.ParamName);
        Assert.Contains("0..64", tooLong.Message, StringComparison.Ordinal);

        var fdRtrTooLong = Assert.Throws<ArgumentException>(() =>
            fdBus.WriteFrame(new StandardRtrFrame { ID = 1, Payload = new byte[9] }));
        Assert.Equal("frame", fdRtrTooLong.ParamName);
        Assert.Contains("0..8", fdRtrTooLong.Message, StringComparison.Ordinal);
        Assert.Contains("Remote transfer request", fdRtrTooLong.Message, StringComparison.OrdinalIgnoreCase);

        fdBus.WriteFrame(new StandardDataFrame { ID = 1, Payload = Enumerable.Range(0, 9).Select(i => (byte)i).ToArray() });
        fdBus.WriteFrame(new ExtendedDataFrame { ID = 0x123, Payload = Enumerable.Range(0, 64).Select(i => (byte)i).ToArray() });
        fdBus.WriteFrame(new StandardRtrFrame { ID = 7, Payload = new byte[8] });

        Assert.Equal(3, fdFake.WrittenFrames.Count);
        Assert.True(fdFake.WrittenFrames[0].IsFd);
        Assert.Equal(9, fdFake.WrittenFrames[0].Payload.Length);
        Assert.True(fdFake.WrittenFrames[1].IsFd);
        Assert.True(fdFake.WrittenFrames[1].IsExtended);
        Assert.Equal(64, fdFake.WrittenFrames[1].Payload.Length);
        Assert.False(fdFake.WrittenFrames[2].IsFd);
        Assert.True(fdFake.WrittenFrames[2].IsRemote);
        Assert.Equal(8, fdFake.WrittenFrames[2].Payload.Length);

        var suppressedFake = new FakeSocketCanSocket(supportsFd: true) { SuppressFdEnable = true };
        using var suppressedBus = CreateBus(suppressedFake, CanBitrate.Can_FD);
        Assert.False(suppressedFake.IsFdEnabled);
        var fdDisabled = Assert.Throws<PlatformNotSupportedException>(() =>
            suppressedBus.WriteFrame(new StandardDataFrame { ID = 2, Payload = new byte[9] }));
        Assert.Contains("CAN-FD is not enabled", fdDisabled.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(suppressedFake.WrittenFrames);

        suppressedBus.WriteFrame(new StandardDataFrame { ID = 2, Payload = new byte[8] });
        Assert.Single(suppressedFake.WrittenFrames);
        Assert.False(suppressedFake.WrittenFrames[0].IsFd);
    }

    [Fact]
    public async Task SocketCanBus_Receives_Background_Frames_And_Raises_FrameReceived()
    {
        var fake = new FakeSocketCanSocket { BackgroundReceiveEnabled = true };
        using var bus = CreateBus(fake, CanBitrate.Can_500kbps);

        var received = new TaskCompletionSource<ICanFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        ICanFrame? eventFrame = null;
        bus.FrameReceived += (_, frame) =>
        {
            eventFrame = frame;
            received.TrySetResult(frame);
        };

        var payload = new byte[] { 1, 2, 3 };
        fake.Enqueue(new SocketCanFrame(0x123, payload));

        var frame = await WaitWithTimeout(received.Task);
        var standard = Assert.IsType<StandardDataFrame>(frame);
        Assert.Equal(0x123, standard.ID);
        Assert.Equal(new byte[] { 1, 2, 3 }, standard.Payload);
        Assert.Same(standard, eventFrame);
        Assert.Equal(new[] { (byte)1, (byte)2, (byte)3 }, standard.Payload);

        payload[0] = 0xFF;
        Assert.Equal(new byte[] { 1, 2, 3 }, standard.Payload);
        Assert.True(bus.IsFrameAvailable());
        var queued = bus.ReadFrame();
        Assert.Same(standard, queued);
    }

    [Fact]
    public void SocketCanBus_ReadFrame_Converts_Frames_And_Clears_Receive_Buffers()
    {
        var fake = new FakeSocketCanSocket();
        using var bus = CreateBus(fake, CanBitrate.Can_500kbps);

        var copiedPayload = new byte[] { 9, 8 };
        fake.Enqueue(
            new SocketCanFrame(0x111, new byte[] { 1, 2 }),
            new SocketCanFrame(0x1234567, new byte[] { 3, 4 }, isExtended: true),
            new SocketCanFrame(0x222, new byte[] { 5 }, isRemote: true),
            new SocketCanFrame(0x123456, new byte[] { 6 }, isExtended: true, isRemote: true),
            new SocketCanFrame(0x55, Array.Empty<byte>()),
            new SocketCanFrame(0x66, copiedPayload));

        Assert.True(bus.IsFrameAvailable());
        var frames = Drain(bus);
        Assert.Equal(6, frames.Count);

        var std = Assert.IsType<StandardDataFrame>(frames[0]);
        Assert.Equal(0x111, std.ID);
        Assert.Equal(new byte[] { 1, 2 }, std.Payload);

        var ext = Assert.IsType<ExtendedDataFrame>(frames[1]);
        Assert.Equal(0x1234567, ext.ID);
        Assert.Equal(new byte[] { 3, 4 }, ext.Payload);

        var stdRtr = Assert.IsType<StandardRtrFrame>(frames[2]);
        Assert.Equal(0x222, stdRtr.ID);
        Assert.Equal(new byte[] { 5 }, stdRtr.Payload);

        var extRtr = Assert.IsType<ExtendedRtrFrame>(frames[3]);
        Assert.Equal(0x123456, extRtr.ID);
        Assert.Equal(new byte[] { 6 }, extRtr.Payload);

        var empty = Assert.IsType<StandardDataFrame>(frames[4]);
        Assert.Equal(0x55, empty.ID);
        Assert.Empty(empty.Payload);

        copiedPayload[0] = 0xEE;
        var cloned = Assert.IsType<StandardDataFrame>(frames[5]);
        Assert.Equal(0x66, cloned.ID);
        Assert.Equal(new byte[] { 9, 8 }, cloned.Payload);

        Assert.False(bus.IsFrameAvailable());
        Assert.Null(bus.ReadFrame());

        fake.Enqueue(
            new SocketCanFrame(0x10, new byte[] { 1 }),
            new SocketCanFrame(0x11, new byte[] { 2 }));
        Assert.True(bus.IsFrameAvailable());
        bus.ClearReceiveBuffers();
        Assert.Equal(1, fake.ClearCallCount);
        Assert.Equal(0, fake.QueuedCount);
        Assert.False(bus.IsFrameAvailable());
        Assert.Null(bus.ReadFrame());

        fake.Enqueue(new SocketCanFrame(0x12, new byte[] { 3 }));
        Assert.True(bus.IsFrameAvailable());
        Assert.Equal(0x12, Assert.IsType<StandardDataFrame>(bus.ReadFrame()).ID);

        fake.Enqueue(
            new SocketCanFrame(0x13, new byte[] { 4 }),
            new SocketCanFrame(0x14, new byte[] { 5 }));
        bus.ClearReceiveBuffers();
        Assert.Equal(2, fake.ClearCallCount);
        Assert.Equal(0, fake.QueuedCount);
        Assert.False(bus.IsFrameAvailable());
    }

    [Fact]
    public void SocketCanBus_Queues_At_Most_1024_Frames_Dropping_Oldest()
    {
        var fake = new FakeSocketCanSocket();
        using var bus = CreateBus(fake, CanBitrate.Can_500kbps);

        var frames = Enumerable.Range(0, 1035)
            .Select(i => new SocketCanFrame(i, new byte[] { (byte)(i & 0xFF) }))
            .ToArray();
        fake.Enqueue(frames);

        for (var i = 0; i < 17; i++)
        {
            Assert.True(bus.IsFrameAvailable());
        }

        Assert.Equal(0, fake.QueuedCount);
        var received = new List<ICanFrame>(1024);
        ICanFrame? frame;
        while ((frame = bus.ReadFrame()) != null)
        {
            received.Add(frame);
        }

        Assert.Equal(1024, received.Count);
        Assert.Equal(11, Assert.IsType<StandardDataFrame>(received[0]).ID);
        Assert.Equal(1034, Assert.IsType<StandardDataFrame>(received[1023]).ID);
        Assert.Null(bus.ReadFrame());
    }

    [Fact]
    public void SocketCanBus_Applies_Acceptance_Filters_In_Software()
    {
        var fake = new FakeSocketCanSocket();
        using var bus = CreateBus(fake, CanBitrate.Can_500kbps);
        Assert.Equal(32, bus.AcceptanceFilters.MaxFilterCount);

        fake.Enqueue(
            new SocketCanFrame(0x123, new byte[] { 1 }),
            new SocketCanFrame(0x123, new byte[] { 2 }, isExtended: true));
        var unfiltered = Drain(bus);
        Assert.Equal(2, unfiltered.Count);
        Assert.IsType<StandardDataFrame>(unfiltered[0]);
        Assert.IsType<ExtendedDataFrame>(unfiltered[1]);

        var standardExact = CanAcceptanceFilter.CreateStandardFilter(0x123);
        bus.AcceptanceFilters.Add(standardExact);
        fake.Enqueue(
            new SocketCanFrame(0x123, new byte[] { 1 }),
            new SocketCanFrame(0x123, new byte[] { 2 }, isExtended: true),
            new SocketCanFrame(0x124, new byte[] { 3 }),
            new SocketCanFrame(0x123, new byte[] { 4 }, isRemote: true),
            new SocketCanFrame(0x124, new byte[] { 5 }, isRemote: true));
        var standardExactFrames = Drain(bus);
        Assert.Equal(2, standardExactFrames.Count);
        Assert.Equal(0x123, Assert.IsType<StandardDataFrame>(standardExactFrames[0]).ID);
        Assert.Equal(0x123, Assert.IsType<StandardRtrFrame>(standardExactFrames[1]).ID);

        bus.AcceptanceFilters.Clear();
        bus.AcceptanceFilters.Add(new CanStandardRangeAcceptanceFilter(0x100, 0x1FF));
        fake.Enqueue(
            new SocketCanFrame(0x0FF, new byte[] { 1 }),
            new SocketCanFrame(0x100, new byte[] { 2 }),
            new SocketCanFrame(0x180, new byte[] { 3 }),
            new SocketCanFrame(0x1FF, new byte[] { 4 }),
            new SocketCanFrame(0x200, new byte[] { 5 }),
            new SocketCanFrame(0x100, new byte[] { 6 }, isExtended: true));
        var standardRange = Drain(bus);
        Assert.Equal(new[] { 0x100, 0x180, 0x1FF }, standardRange.Select(f => Assert.IsType<StandardDataFrame>(f).ID).ToArray());

        bus.AcceptanceFilters.Clear();
        bus.AcceptanceFilters.Add(new CanExtendedExactAcceptanceFilter(0x120));
        fake.Enqueue(
            new SocketCanFrame(0x120, new byte[] { 1 }, isExtended: true),
            new SocketCanFrame(0x121, new byte[] { 2 }, isExtended: true),
            new SocketCanFrame(0x120, new byte[] { 3 }));
        var extendedExact = Drain(bus);
        Assert.Single(extendedExact);
        Assert.Equal(0x120, Assert.IsType<ExtendedDataFrame>(extendedExact[0]).ID);

        bus.AcceptanceFilters.Clear();
        bus.AcceptanceFilters.Add(new CanExtendedRangeAcceptanceFilter(0x1000, 0x1FFF));
        fake.Enqueue(
            new SocketCanFrame(0x0FFF, new byte[] { 1 }, isExtended: true),
            new SocketCanFrame(0x1000, new byte[] { 2 }, isExtended: true),
            new SocketCanFrame(0x1800, new byte[] { 3 }, isExtended: true),
            new SocketCanFrame(0x1FFF, new byte[] { 4 }, isExtended: true),
            new SocketCanFrame(0x2000, new byte[] { 5 }, isExtended: true),
            new SocketCanFrame(0x1FF, new byte[] { 6 }));
        var extendedRange = Drain(bus);
        Assert.Equal(new[] { 0x1000, 0x1800, 0x1FFF }, extendedRange.Select(f => Assert.IsType<ExtendedDataFrame>(f).ID).ToArray());
        Assert.All(extendedRange, f => Assert.IsType<ExtendedDataFrame>(f));

        bus.AcceptanceFilters.Clear();
        var stdFilter = new CanStandardExactAcceptanceFilter(0x100);
        var extFilter = new CanExtendedExactAcceptanceFilter(0x200);
        bus.AcceptanceFilters.Add(stdFilter);
        bus.AcceptanceFilters.Add(extFilter);
        fake.Enqueue(
            new SocketCanFrame(0x100, new byte[] { 1 }),
            new SocketCanFrame(0x200, new byte[] { 2 }),
            new SocketCanFrame(0x200, new byte[] { 3 }, isExtended: true),
            new SocketCanFrame(0x100, new byte[] { 4 }, isExtended: true));
        var combined = Drain(bus);
        Assert.Equal(2, combined.Count);
        Assert.Equal(0x100, Assert.IsType<StandardDataFrame>(combined[0]).ID);
        Assert.Equal(0x200, Assert.IsType<ExtendedDataFrame>(combined[1]).ID);

        bus.AcceptanceFilters.Remove(stdFilter);
        fake.Enqueue(
            new SocketCanFrame(0x100, new byte[] { 1 }),
            new SocketCanFrame(0x200, new byte[] { 2 }, isExtended: true));
        var afterRemove = Drain(bus);
        Assert.Single(afterRemove);
        Assert.IsType<ExtendedDataFrame>(afterRemove[0]);

        bus.AcceptanceFilters.Clear();
        fake.Enqueue(new SocketCanFrame(0x100, new byte[] { 1 }));
        Assert.Single(Drain(bus));

        for (short i = 0; i < 32; i++)
        {
            bus.AcceptanceFilters.Add(new CanStandardExactAcceptanceFilter(i));
        }

        Assert.Equal(32, bus.AcceptanceFilters.Count);
        var full = Assert.Throws<ArgumentOutOfRangeException>(() =>
            bus.AcceptanceFilters.Add(new CanStandardExactAcceptanceFilter(100)));
        Assert.Contains("32", full.Message, StringComparison.Ordinal);
        Assert.Equal(32, bus.AcceptanceFilters.Count);
        bus.AcceptanceFilters.Clear();
        Assert.Equal(0, bus.AcceptanceFilters.Count);
    }

    [Fact]
    public void SocketCanBus_Error_Frames_Bypass_Filters_And_Handler_Exceptions_Are_Swallowed()
    {
        var fake = new FakeSocketCanSocket();
        using var bus = CreateBus(fake, CanBitrate.Can_500kbps);
        bus.AcceptanceFilters.Add(new CanStandardExactAcceptanceFilter(0x123));

        var errors = new List<CanErrorInfo>();
        bus.BusError += (_, info) => errors.Add(info);
        var frameEvents = 0;
        bus.FrameReceived += (_, _) => Interlocked.Increment(ref frameEvents);

        fake.Enqueue(new SocketCanFrame(
            0x0,
            isError: true,
            errorInfo: new CanErrorInfo { TransmitErrorCount = 7, ReceiveErrorCount = 3 }));
        Assert.False(bus.IsFrameAvailable());
        Assert.Single(errors);
        Assert.Equal(7, errors[0].TransmitErrorCount);
        Assert.Equal(3, errors[0].ReceiveErrorCount);
        Assert.Equal(0, Volatile.Read(ref frameEvents));
        Assert.Null(bus.ReadFrame());

        fake.Enqueue(new SocketCanFrame(0x1, isError: true));
        Assert.False(bus.IsFrameAvailable());
        Assert.Equal(2, errors.Count);
        Assert.Equal(0, errors[1].TransmitErrorCount);
        Assert.Equal(0, errors[1].ReceiveErrorCount);

        bus.BusError += (_, _) => throw new InvalidOperationException("consumer error handler failure");
        fake.Enqueue(new SocketCanFrame(0x2, isError: true));
        Assert.False(bus.IsFrameAvailable());
        Assert.Equal(3, errors.Count);

        bus.FrameReceived += (_, _) => throw new InvalidOperationException("consumer frame handler failure");
        fake.Enqueue(new SocketCanFrame(0x123, new byte[] { 1 }));
        Assert.True(bus.IsFrameAvailable());
        var frame = Assert.IsType<StandardDataFrame>(bus.ReadFrame());
        Assert.Equal(0x123, frame.ID);
        Assert.Equal(1, Volatile.Read(ref frameEvents));
    }

    [Fact]
    public async Task SocketCanBus_ReceiveLoop_Exception_Raises_BusError_And_Continues()
    {
        var fake = new FakeSocketCanSocket { BackgroundReceiveEnabled = true };
        using var bus = CreateBus(fake, CanBitrate.Can_500kbps);

        var errorReceived = new TaskCompletionSource<CanErrorInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        bus.BusError += (_, info) => errorReceived.TrySetResult(info);
        var frameReceived = new TaskCompletionSource<ICanFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        bus.FrameReceived += (_, frame) => frameReceived.TrySetResult(frame);

        fake.BackgroundReadException = new IOException("socket read boom");
        var error = await WaitWithTimeout(errorReceived.Task);
        Assert.NotNull(error);
        Assert.Equal(0, error.TransmitErrorCount);
        Assert.Equal(0, error.ReceiveErrorCount);
        Assert.False(bus.IsFrameAvailable());

        fake.Enqueue(new SocketCanFrame(0x77, new byte[] { 0xAA, 0xBB }));
        var frame = await WaitWithTimeout(frameReceived.Task);
        var data = Assert.IsType<StandardDataFrame>(frame);
        Assert.Equal(0x77, data.ID);
        Assert.Equal(new byte[] { 0xAA, 0xBB }, data.Payload);
    }

    [Fact]
    public void SocketCanBus_Dispose_Is_Idempotent_Stops_Receive_Thread_And_Rejects_Post_Dispose_Operations()
    {
        var fake = new FakeSocketCanSocket();
        var bus = CreateBus(fake, CanBitrate.Can_500kbps);

        fake.Enqueue(new SocketCanFrame(0x123, new byte[] { 1 }));
        Assert.True(bus.IsFrameAvailable());

        fake.DisposeException = new IOException("socket dispose failed");
        var stopwatch = Stopwatch.StartNew();
        bus.Dispose();
        stopwatch.Stop();
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2));
        Assert.True(bus.IsDisposed);
        Assert.Equal(1, fake.DisposeCallCount);

        var readsAfterDispose = fake.TryReadFrameCallCount;
        Thread.Sleep(150);
        Assert.Equal(readsAfterDispose, fake.TryReadFrameCallCount);

        bus.Dispose();
        Assert.Equal(1, fake.DisposeCallCount);

        var queueField = typeof(ArduinoVentunoQ.SocketCanBus).GetField(
            "_receivedFrames",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(queueField);
        var queue = Assert.IsType<Queue<ICanFrame>>(queueField!.GetValue(bus));
        Assert.Empty(queue);

        Assert.Throws<ObjectDisposedException>(() => _ = bus.BitRate);
        Assert.Throws<ObjectDisposedException>(() => bus.BitRate = CanBitrate.Can_250kbps);
        Assert.Throws<ObjectDisposedException>(() =>
            bus.WriteFrame(new StandardDataFrame { ID = 1, Payload = new byte[] { 1 } }));
        Assert.Throws<ObjectDisposedException>(() => bus.IsFrameAvailable());
        Assert.Throws<ObjectDisposedException>(() => bus.ReadFrame());
        Assert.Throws<ObjectDisposedException>(() => bus.ClearReceiveBuffers());
        Assert.Empty(fake.WrittenFrames);
        Assert.Equal(1, fake.DisposeCallCount);
    }

    [Fact]
    public void LinuxSocketCanTransport_DiscoverCanInterfaces_Filters_And_Sorts_Sysfs()
    {
        using var temp = new TempSysFs();
        Assert.Empty(LinuxSocketCanTransport.DiscoverCanInterfaces(temp.Root));

        temp.AddInterface("can0", "280\n", "1", "16", "0x1003", "up");
        temp.AddInterface("can1", "280", "2", "72", "0x1003", "up");
        temp.AddInterface("can2", "280", "2", "16", "0x1003", "up");
        temp.AddInterface("eth0", "1", "3", "1500", "0x1003", "up");
        temp.AddInterface("badtype", "not-an-int", "4", "1500", "0x1003", "up");
        temp.AddInterface("notype", null, "5", "1500", "0x1003", "up");

        var interfaces = LinuxSocketCanTransport.DiscoverCanInterfaces(temp.Root);
        Assert.Equal(new[] { "can0", "can1", "can2" }, interfaces.Select(i => i.Name).ToArray());
        Assert.Equal(new[] { 1, 2, 2 }, interfaces.Select(i => i.IfIndex).ToArray());
        Assert.Equal(new[] { 16, 72, 16 }, interfaces.Select(i => i.Mtu).ToArray());
        Assert.Equal(new[] { false, true, false }, interfaces.Select(i => i.SupportsFd).ToArray());

        var missing = Assert.Throws<PlatformNotSupportedException>(() =>
            LinuxSocketCanTransport.DiscoverCanInterfaces(temp.Root + "-missing"));
        Assert.Contains("does not exist", missing.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MCU GPIO", missing.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<PlatformNotSupportedException>(() => LinuxSocketCanTransport.DiscoverCanInterfaces(string.Empty));
        Assert.Throws<PlatformNotSupportedException>(() => LinuxSocketCanTransport.DiscoverCanInterfaces("   "));

        using var malformed = new TempSysFs();
        malformed.AddInterface("canx", "280", "abc", null, null, null);
        var tolerated = Assert.Single(LinuxSocketCanTransport.DiscoverCanInterfaces(malformed.Root));
        Assert.Equal("canx", tolerated.Name);
        Assert.Equal(0, tolerated.IfIndex);
        Assert.Equal(0, tolerated.Mtu);
        Assert.False(tolerated.SupportsFd);
    }

    [Fact]
    public void LinuxSocketCanTransport_GetVerifiedInterface_Validates_State_And_CanFd()
    {
        using var temp = new TempSysFs();
        temp.AddInterface("can0", "280", "1", "16", "0x1003", "up");

        var info = LinuxSocketCanTransport.GetVerifiedInterface(temp.Root, 0, requireFd: false);
        Assert.Equal("can0", info.Name);
        Assert.Equal(1, info.IfIndex);
        Assert.Equal(16, info.Mtu);
        Assert.False(info.SupportsFd);

        var fdRequired = Assert.Throws<PlatformNotSupportedException>(() =>
            LinuxSocketCanTransport.GetVerifiedInterface(temp.Root, 0, requireFd: true));
        Assert.Contains("CAN-FD", fdRequired.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("72", fdRequired.Message, StringComparison.Ordinal);
        Assert.Contains("can0", fdRequired.Message, StringComparison.Ordinal);

        temp.WriteFile("can0", "mtu", "72");
        var fdInfo = LinuxSocketCanTransport.GetVerifiedInterface(temp.Root, 0, requireFd: true);
        Assert.Equal(72, fdInfo.Mtu);
        Assert.True(fdInfo.SupportsFd);

        var missingBus = Assert.Throws<PlatformNotSupportedException>(() =>
            LinuxSocketCanTransport.GetVerifiedInterface(temp.Root, 1, requireFd: false));
        Assert.Contains("can0 (ifindex 1)", missingBus.Message, StringComparison.Ordinal);
        Assert.Contains("MCU GPIO", missingBus.Message, StringComparison.OrdinalIgnoreCase);
        var negativeBus = Assert.Throws<PlatformNotSupportedException>(() =>
            LinuxSocketCanTransport.GetVerifiedInterface(temp.Root, -1, requireFd: false));
        Assert.Contains("can0 (ifindex 1)", negativeBus.Message, StringComparison.Ordinal);

        using var empty = new TempSysFs();
        var none = Assert.Throws<PlatformNotSupportedException>(() =>
            LinuxSocketCanTransport.GetVerifiedInterface(empty.Root, 0, requireFd: false));
        Assert.Contains("<none>", none.Message, StringComparison.Ordinal);
        Assert.Contains("MCU GPIO", none.Message, StringComparison.OrdinalIgnoreCase);

        temp.WriteFile("can0", "flags", "0x1002");
        temp.WriteFile("can0", "operstate", "up");
        var downFlag = Assert.Throws<PlatformNotSupportedException>(() =>
            LinuxSocketCanTransport.GetVerifiedInterface(temp.Root, 0, requireFd: false));
        Assert.Contains("down or not operationally up", downFlag.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Bring the interface up", downFlag.Message, StringComparison.Ordinal);

        temp.WriteFile("can0", "flags", "0x1003");
        temp.WriteFile("can0", "operstate", "down");
        var downState = Assert.Throws<PlatformNotSupportedException>(() =>
            LinuxSocketCanTransport.GetVerifiedInterface(temp.Root, 0, requireFd: false));
        Assert.Contains("down or not operationally up", downState.Message, StringComparison.OrdinalIgnoreCase);

        temp.WriteFile("can0", "flags", "not-hex");
        var malformedFlag = Assert.Throws<PlatformNotSupportedException>(() =>
            LinuxSocketCanTransport.GetVerifiedInterface(temp.Root, 0, requireFd: false));
        Assert.Contains("Unable to read the state flags", malformedFlag.Message, StringComparison.OrdinalIgnoreCase);

        temp.DeleteFile("can0", "flags");
        var missingFlag = Assert.Throws<PlatformNotSupportedException>(() =>
            LinuxSocketCanTransport.GetVerifiedInterface(temp.Root, 0, requireFd: false));
        Assert.Contains("no longer present or its flags are unreadable", missingFlag.Message, StringComparison.OrdinalIgnoreCase);

        temp.WriteFile("can0", "flags", "1003");
        temp.WriteFile("can0", "operstate", "up");
        Assert.Equal("can0", LinuxSocketCanTransport.GetVerifiedInterface(temp.Root, 0, requireFd: false).Name);

        temp.WriteFile("can0", "flags", "0X1003");
        temp.DeleteFile("can0", "operstate");
        Assert.Equal("can0", LinuxSocketCanTransport.GetVerifiedInterface(temp.Root, 0, requireFd: false).Name);

        using var longName = new TempSysFs();
        longName.AddInterface("can1234567890123", "280", "1", "16", "0x1003", "up");
        var tooLong = Assert.Throws<PlatformNotSupportedException>(() =>
            LinuxSocketCanTransport.GetVerifiedInterface(longName.Root, 0, requireFd: false));
        Assert.Contains("exceeds", tooLong.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("IFNAMSIZ", tooLong.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(13, typeof(UnauthorizedAccessException))]
    [InlineData(1, typeof(UnauthorizedAccessException))]
    [InlineData(97, typeof(PlatformNotSupportedException))]
    [InlineData(93, typeof(PlatformNotSupportedException))]
    [InlineData(95, typeof(PlatformNotSupportedException))]
    [InlineData(19, typeof(PlatformNotSupportedException))]
    [InlineData(100, typeof(PlatformNotSupportedException))]
    [InlineData(101, typeof(PlatformNotSupportedException))]
    [InlineData(22, typeof(PlatformNotSupportedException))]
    [InlineData(5, typeof(IOException))]
    [InlineData(11, typeof(IOException))]
    public void LinuxSocketCanTransport_MapNativeError_Maps_Errno_Values(int errno, Type expectedType)
    {
        var exception = LinuxSocketCanTransport.MapNativeError(errno, "unit test operation");
        Assert.Equal(expectedType, exception.GetType());
        Assert.Contains("unit test operation", exception.Message, StringComparison.Ordinal);
        Assert.Contains($"errno {errno}", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LinuxSocketCanTransport_OpenSocket_Validates_Arguments_And_Sysfs_State()
    {
        var missingPath = Path.Combine(Path.GetTempPath(), "m4l-ventunoq-socketcan-" + Guid.NewGuid().ToString("N"));
        var missingTransport = new LinuxSocketCanTransport(missingPath);

        var negativeBus = Assert.Throws<ArgumentOutOfRangeException>(() =>
            missingTransport.OpenSocket(-1, CanBitrate.Can_500kbps));
        Assert.Equal("busNumber", negativeBus.ParamName);
        var undefinedBitrate = Assert.Throws<ArgumentOutOfRangeException>(() =>
            missingTransport.OpenSocket(0, (CanBitrate)1234));
        Assert.Equal("bitrate", undefinedBitrate.ParamName);
        var missing = Assert.Throws<PlatformNotSupportedException>(() =>
            missingTransport.OpenSocket(0, CanBitrate.Can_500kbps));
        Assert.Contains("does not exist", missing.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MCU GPIO", missing.Message, StringComparison.OrdinalIgnoreCase);

        using var downTemp = new TempSysFs();
        downTemp.AddInterface("can0", "280", "1", "16", "0x1002", "up");
        var downTransport = new LinuxSocketCanTransport(downTemp.Root);
        var down = Assert.Throws<PlatformNotSupportedException>(() =>
            downTransport.OpenSocket(0, CanBitrate.Can_500kbps));
        Assert.Contains("Bring the interface up", down.Message, StringComparison.Ordinal);

        using var classicTemp = new TempSysFs();
        classicTemp.AddInterface("can0", "280", "1", "16", "0x1003", "up");
        var classicTransport = new LinuxSocketCanTransport(classicTemp.Root);
        var noFd = Assert.Throws<PlatformNotSupportedException>(() =>
            classicTransport.OpenSocket(0, CanBitrate.Can_FD));
        Assert.Contains("CAN-FD", noFd.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("72", noFd.Message, StringComparison.Ordinal);
    }

    private sealed class TempSysFs : IDisposable
    {
        private readonly string _root;

        public TempSysFs()
        {
            _root = Path.Combine(Path.GetTempPath(), "m4l-ventunoq-socketcan-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public string Root => _root;

        public void AddInterface(
            string name,
            string? type,
            string? ifIndex,
            string? mtu,
            string? flags,
            string? operstate)
        {
            var path = Path.Combine(_root, name);
            Directory.CreateDirectory(path);
            if (type != null)
            {
                File.WriteAllText(Path.Combine(path, "type"), type);
            }

            if (ifIndex != null)
            {
                File.WriteAllText(Path.Combine(path, "ifindex"), ifIndex);
            }

            if (mtu != null)
            {
                File.WriteAllText(Path.Combine(path, "mtu"), mtu);
            }

            if (flags != null)
            {
                File.WriteAllText(Path.Combine(path, "flags"), flags);
            }

            if (operstate != null)
            {
                File.WriteAllText(Path.Combine(path, "operstate"), operstate);
            }
        }

        public void WriteFile(string interfaceName, string fileName, string contents)
        {
            File.WriteAllText(Path.Combine(_root, interfaceName, fileName), contents);
        }

        public void DeleteFile(string interfaceName, string fileName)
        {
            var path = Path.Combine(_root, interfaceName, fileName);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_root))
                {
                    Directory.Delete(_root, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
