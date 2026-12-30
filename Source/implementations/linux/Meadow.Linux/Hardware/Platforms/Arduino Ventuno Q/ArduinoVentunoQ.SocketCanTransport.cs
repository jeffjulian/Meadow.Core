using Meadow.Hardware;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Meadow;

/// <summary>
/// Describes a verified Linux SocketCAN interface discovered from sysfs.
/// </summary>
internal sealed class SocketCanInterfaceInfo
{
    public SocketCanInterfaceInfo(string name, int ifIndex, int mtu)
    {
        Name = name;
        IfIndex = ifIndex;
        Mtu = mtu;
    }

    public string Name { get; }

    public int IfIndex { get; }

    public int Mtu { get; }

    public bool SupportsFd => Mtu >= LinuxSocketCanTransport.CanFdMtu;
}

/// <summary>
/// Provides Linux SocketCAN interface discovery and raw SocketCAN transport for the Arduino VENTUNO Q.
/// </summary>
internal sealed class LinuxSocketCanTransport : ISocketCanTransport
{
    internal const int CanFdMtu = 72;
    internal const int ClassicCanMtu = 16;
    private const int AfCan = 29;
    private const int SockRaw = 3;
    private const int SockCloexec = 0x80000;
    private const int CanRawProtocol = 1;
    private const int SolCanRaw = 101;
    private const int CanRawFdFrames = 5;
    private const int CanRawErrFilter = 2;
    private const int CanErrMask = 0x1FFFFFFF;
    private const int ArpHRdCan = 280;
    private const nuint Siocgifindex = 0x8933;
    private const int Eintr = 4;
    private const int Eagain = 11;
    private const int Eacces = 13;
    private const int Efault = 14;
    private const int Einval = 22;
    private const int Enodev = 19;
    private const int Eperm = 1;
    private const int Eprototype = 93;
    private const int Eafnosupport = 97;
    private const int Enetdown = 100;
    private const int Enetunreach = 101;
    private const int EprodSupport = 95;

    private readonly string _sysClassNetPath;

    public LinuxSocketCanTransport(string sysClassNetPath = "/sys/class/net")
    {
        _sysClassNetPath = sysClassNetPath;
    }

    /// <inheritdoc/>
    public ISocketCanSocket OpenSocket(int busNumber, CanBitrate bitrate)
    {
        if (busNumber < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(busNumber), busNumber, "CAN bus number must not be negative.");
        }

        if (!Enum.IsDefined(typeof(CanBitrate), bitrate))
        {
            throw new ArgumentOutOfRangeException(nameof(bitrate), bitrate, "Unknown CAN bitrate.");
        }

        var requireFd = bitrate == CanBitrate.Can_FD;
        var info = GetVerifiedInterface(_sysClassNetPath, busNumber, requireFd);
        var fd = SocketCanNative.socket(AfCan, SockRaw | SockCloexec, CanRawProtocol);
        if (fd < 0)
        {
            throw MapNativeError(
                Marshal.GetLastWin32Error(),
                $"Unable to open a raw SocketCAN socket for interface '{info.Name}' (bus {busNumber})");
        }

        LinuxSocketCanSocket? socket = null;
        var ownedFd = fd;
        try
        {
            var ifIndex = GetInterfaceIndex(fd, info.Name);
            BindSocket(fd, ifIndex, info.Name);
            socket = new LinuxSocketCanSocket(fd, info);
            ownedFd = -1;
            try
            {
                socket.Configure(enableFd: requireFd);
            }
            catch
            {
                socket.Dispose();
                throw;
            }

            return socket;
        }
        catch
        {
            if (ownedFd >= 0)
            {
                SocketCanNative.close(ownedFd);
            }

            throw;
        }
    }

    internal static IReadOnlyList<SocketCanInterfaceInfo> DiscoverCanInterfaces(string sysClassNetPath)
    {
        if (string.IsNullOrWhiteSpace(sysClassNetPath) || !Directory.Exists(sysClassNetPath))
        {
            throw new PlatformNotSupportedException(
                $"Unable to discover SocketCAN interfaces: sysfs network class path '{sysClassNetPath}' does not exist or is inaccessible. " +
                "No CAN interface is assumed and the Arduino VENTUNO Q never falls back to MCU GPIO bit-banging.");
        }

        List<string> directoryNames;
        try
        {
            directoryNames = Directory.GetDirectories(sysClassNetPath)
                .Select(Path.GetFileName)
                .Where(static name => !string.IsNullOrEmpty(name))
                .Select(static name => name!)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PlatformNotSupportedException(
                $"Unable to enumerate Linux network interfaces under '{sysClassNetPath}' for SocketCAN discovery. " +
                "Ensure sysfs is mounted and readable. No MCU GPIO bit-bang fallback is used.",
                ex);
        }

        var discovered = new List<SocketCanInterfaceInfo>();
        foreach (var name in directoryNames)
        {
            var interfacePath = Path.Combine(sysClassNetPath, name);
            var typeText = TryReadText(Path.Combine(interfacePath, "type"));
            if (typeText == null || !int.TryParse(typeText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var type))
            {
                continue;
            }

            if (type != ArpHRdCan)
            {
                continue;
            }

            var ifIndex = 0;
            var ifIndexText = TryReadText(Path.Combine(interfacePath, "ifindex"));
            if (ifIndexText != null)
            {
                _ = int.TryParse(ifIndexText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ifIndex);
            }

            var mtu = 0;
            var mtuText = TryReadText(Path.Combine(interfacePath, "mtu"));
            if (mtuText != null)
            {
                _ = int.TryParse(mtuText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out mtu);
            }

            discovered.Add(new SocketCanInterfaceInfo(name, ifIndex, mtu));
        }

        return discovered
            .OrderBy(static info => info.IfIndex)
            .ThenBy(static info => info.Name, StringComparer.Ordinal)
            .ToList();
    }

    internal static SocketCanInterfaceInfo GetVerifiedInterface(string sysClassNetPath, int busNumber, bool requireFd)
    {
        var interfaces = DiscoverCanInterfaces(sysClassNetPath);
        if (busNumber < 0 || busNumber >= interfaces.Count)
        {
            var available = interfaces.Count == 0
                ? "<none>"
                : string.Join(", ", interfaces.Select(static i => $"{i.Name} (ifindex {i.IfIndex})"));
            throw new PlatformNotSupportedException(
                $"No SocketCAN interface is available for CAN bus {busNumber}. Discovered verified SocketCAN interfaces: {available}. " +
                "Ensure a SocketCAN-capable interface is present and enumerated under /sys/class/net; " +
                "the Arduino VENTUNO Q never falls back to MCU GPIO bit-banging.");
        }

        var info = interfaces[busNumber];
        if (info.Name.Length > 15)
        {
            throw new PlatformNotSupportedException(
                $"SocketCAN interface name '{info.Name}' exceeds the Linux IFNAMSIZ limit and cannot be bound.");
        }

        var interfacePath = Path.Combine(sysClassNetPath, info.Name);
        var flagsText = TryReadText(Path.Combine(interfacePath, "flags"));
        if (flagsText == null)
        {
            throw new PlatformNotSupportedException(
                $"SocketCAN interface '{info.Name}' (bus {busNumber}) is no longer present or its flags are unreadable under '{interfacePath}'. " +
                "Ensure the interface remains available and no MCU GPIO bit-bang fallback is used.");
        }

        int flags;
        try
        {
            var normalizedFlags = flagsText.Trim();
            if (normalizedFlags.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                normalizedFlags = normalizedFlags.Substring(2);
            }

            flags = int.Parse(normalizedFlags, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
        {
            throw new PlatformNotSupportedException(
                $"Unable to read the state flags of SocketCAN interface '{info.Name}' (bus {busNumber}) from '{interfacePath}'.",
                ex);
        }

        var operstate = TryReadText(Path.Combine(interfacePath, "operstate"))?.Trim();
        if ((flags & 0x1) == 0 || string.Equals(operstate, "down", StringComparison.OrdinalIgnoreCase))
        {
            throw new PlatformNotSupportedException(
                $"SocketCAN interface '{info.Name}' (bus {busNumber}) is down or not operationally up. " +
                "Bring the interface up with OS networking tools before creating a CAN bus; no MCU GPIO bit-bang fallback is used.");
        }

        var mtu = info.Mtu;
        var mtuText = TryReadText(Path.Combine(interfacePath, "mtu"));
        if (mtuText != null && int.TryParse(mtuText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMtu))
        {
            mtu = parsedMtu;
        }

        if (requireFd && mtu < CanFdMtu)
        {
            throw new PlatformNotSupportedException(
                $"CAN-FD is not enabled or supported on SocketCAN interface '{info.Name}' (bus {busNumber}, MTU {mtu}). " +
                $"CAN-FD requires a CAN-FD capable interface configured with MTU {CanFdMtu}; classic CAN payloads are limited to 8 bytes.");
        }

        return new SocketCanInterfaceInfo(info.Name, info.IfIndex, mtu);
    }

    internal static Exception MapNativeError(int errno, string operation)
    {
        var detail = DescribeErrno(errno);
        switch (errno)
        {
            case Eacces:
            case Eperm:
                return new UnauthorizedAccessException(
                    $"{operation} failed: permission denied (errno {errno}: {detail}). " +
                    "Ensure the process has CAP_NET_RAW or the required SocketCAN device permissions.");
            case Eafnosupport:
            case Eprototype:
            case EprodSupport:
                return new PlatformNotSupportedException(
                    $"{operation} failed: SocketCAN (AF_CAN) is not supported by the running kernel (errno {errno}: {detail}). " +
                    "No MCU GPIO bit-bang fallback is used.");
            case Enodev:
            case Enetdown:
            case Enetunreach:
                return new PlatformNotSupportedException(
                    $"{operation} failed: the SocketCAN interface is down or unavailable (errno {errno}: {detail}). " +
                    "Bring the interface up before use; no MCU GPIO bit-bang fallback is used.");
            case Einval:
                return new PlatformNotSupportedException(
                    $"{operation} failed: the SocketCAN request or CAN-FD frame was rejected by the interface (errno {errno}: {detail}).");
            default:
                return new IOException($"{operation} failed (errno {errno}: {detail}).");
        }
    }

    private static string DescribeErrno(int errno)
    {
        try
        {
            return new Win32Exception(errno).Message;
        }
        catch
        {
            return "unknown error";
        }
    }

    private static string? TryReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static int GetInterfaceIndex(int fd, string interfaceName)
    {
        var nameBytes = Encoding.ASCII.GetBytes(interfaceName);
        if (nameBytes.Length > 15)
        {
            throw new PlatformNotSupportedException(
                $"SocketCAN interface name '{interfaceName}' exceeds the Linux IFNAMSIZ limit and cannot be bound.");
        }

        var buffer = Marshal.AllocHGlobal(40);
        try
        {
            Marshal.Copy(new byte[40], 0, buffer, 40);
            Marshal.Copy(nameBytes, 0, buffer, nameBytes.Length);
            if (SocketCanNative.ioctl(fd, Siocgifindex, buffer) != 0)
            {
                var errno = Marshal.GetLastWin32Error();
                throw MapNativeError(errno, $"Unable to resolve the interface index for SocketCAN interface '{interfaceName}'");
            }

            return Marshal.ReadInt32(buffer, 16);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void BindSocket(int fd, int ifIndex, string interfaceName)
    {
        var buffer = Marshal.AllocHGlobal(24);
        try
        {
            Marshal.Copy(new byte[24], 0, buffer, 24);
            Marshal.WriteInt16(buffer, 0, AfCan);
            Marshal.WriteInt32(buffer, 4, ifIndex);
            if (SocketCanNative.bind(fd, buffer, 24) != 0)
            {
                var errno = Marshal.GetLastWin32Error();
                throw MapNativeError(errno, $"Unable to bind raw SocketCAN socket to interface '{interfaceName}'");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}

/// <summary>
/// Represents one open Linux raw SocketCAN socket.
/// </summary>
internal sealed class LinuxSocketCanSocket : ISocketCanSocket
{
    private readonly int _fd;
    private readonly SocketCanInterfaceInfo _info;
    private bool _fdEnabled;
    private int _disposed;

    public LinuxSocketCanSocket(int fd, SocketCanInterfaceInfo info)
    {
        _fd = fd;
        _info = info ?? throw new ArgumentNullException(nameof(info));
    }

    /// <inheritdoc/>
    public string InterfaceName => _info.Name;

    /// <inheritdoc/>
    public bool SupportsFd => _info.SupportsFd;

    /// <inheritdoc/>
    public bool IsFdEnabled => _fdEnabled;

    public void Configure(bool enableFd)
    {
        var errorMask = 0x1FFFFFFF;
        if (SocketCanNative.setsockopt(_fd, 101, 2, ref errorMask, 4) != 0)
        {
            var errno = Marshal.GetLastWin32Error();
            throw LinuxSocketCanTransport.MapNativeError(
                errno,
                $"Unable to enable SocketCAN error frame reporting on interface '{_info.Name}'");
        }

        if (enableFd)
        {
            SetFdEnabled(true);
        }
    }

    /// <inheritdoc/>
    public void SetFdEnabled(bool enabled)
    {
        ThrowIfDisposed();
        if (_fdEnabled == enabled)
        {
            return;
        }

        if (enabled && !_info.SupportsFd)
        {
            throw new PlatformNotSupportedException(
                $"CAN-FD is not enabled or supported on SocketCAN interface '{_info.Name}' (MTU {_info.Mtu}). " +
                $"CAN-FD requires MTU {LinuxSocketCanTransport.CanFdMtu}.");
        }

        var value = enabled ? 1 : 0;
        if (SocketCanNative.setsockopt(_fd, 101, 5, ref value, 4) != 0)
        {
            var errno = Marshal.GetLastWin32Error();
            if (enabled)
            {
                throw new PlatformNotSupportedException(
                    $"Unable to enable CAN-FD frames on SocketCAN interface '{_info.Name}' (errno {errno}: " +
                    $"{new Win32Exception(errno).Message}). Configure CAN-FD on the interface before use.");
            }

            throw LinuxSocketCanTransport.MapNativeError(
                errno,
                $"Unable to disable CAN-FD frames on SocketCAN interface '{_info.Name}'");
        }

        _fdEnabled = enabled;
    }

    /// <inheritdoc/>
    public void WriteFrame(SocketCanFrame frame)
    {
        ThrowIfDisposed();
        if (frame.IsFd && !_fdEnabled)
        {
            throw new PlatformNotSupportedException(
                $"CAN-FD frames are not enabled on SocketCAN interface '{_info.Name}'. " +
                "Create the bus with CanBitrate.Can_FD on a CAN-FD capable interface.");
        }

        if (frame.IsFd && frame.Payload.Length > 64)
        {
            throw new ArgumentException(
                $"CAN-FD payload length must be 0..64 bytes; received {frame.Payload.Length} bytes.",
                nameof(frame));
        }

        if (!frame.IsFd && frame.Payload.Length > 8)
        {
            throw new ArgumentException(
                $"Classic CAN payload length must be 0..8 bytes; received {frame.Payload.Length} bytes.",
                nameof(frame));
        }

        var frameLength = frame.IsFd ? 72 : 16;
        var buffer = new byte[frameLength];
        uint rawId = (uint)frame.Id & (frame.IsExtended ? 0x1FFFFFFFU : 0x7FFU);
        if (frame.IsExtended)
        {
            rawId |= 0x80000000U;
        }

        if (frame.IsRemote)
        {
            rawId |= 0x40000000U;
        }

        buffer[0] = (byte)(rawId & 0xFF);
        buffer[1] = (byte)((rawId >> 8) & 0xFF);
        buffer[2] = (byte)((rawId >> 16) & 0xFF);
        buffer[3] = (byte)((rawId >> 24) & 0xFF);
        var dataLength = frame.IsRemote ? Math.Min(frame.Payload.Length, 8) : Math.Min(frame.Payload.Length, frame.IsFd ? 64 : 8);
        buffer[4] = (byte)dataLength;
        if (!frame.IsRemote && dataLength > 0)
        {
            Buffer.BlockCopy(frame.Payload, 0, buffer, 8, dataLength);
        }

        nint written;
        do
        {
            written = SocketCanNative.write(_fd, buffer, (nuint)buffer.Length);
        }
        while (written < 0 && Marshal.GetLastWin32Error() == 4);

        if (written < 0)
        {
            var errno = Marshal.GetLastWin32Error();
            throw LinuxSocketCanTransport.MapNativeError(
                errno,
                $"SocketCAN write on interface '{_info.Name}'");
        }

        if (written != buffer.Length)
        {
            throw new IOException(
                $"SocketCAN write on interface '{_info.Name}' wrote {written} of {buffer.Length} bytes.");
        }
    }

    /// <inheritdoc/>
    public bool TryReadFrame(int timeoutMilliseconds, out SocketCanFrame frame)
    {
        ThrowIfDisposed();
        if (timeoutMilliseconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds), timeoutMilliseconds, "Timeout must not be negative.");
        }

        frame = default;
        var pollFd = new Interop.pollfd
        {
            fd = _fd,
            events = Interop.PollEvent.POLLIN
        };

        int pollResult;
        do
        {
            pollResult = Interop.poll(ref pollFd, 1, timeoutMilliseconds);
        }
        while (pollResult < 0 && Marshal.GetLastWin32Error() == 4);

        if (pollResult < 0)
        {
            var errno = Marshal.GetLastWin32Error();
            throw LinuxSocketCanTransport.MapNativeError(
                errno,
                $"SocketCAN poll on interface '{_info.Name}'");
        }

        if (pollResult == 0)
        {
            return false;
        }

        if ((pollFd.revents & Interop.PollEvent.POLLNVAL) != 0)
        {
            throw new IOException($"SocketCAN file descriptor for interface '{_info.Name}' is no longer valid.");
        }

        if ((pollFd.revents & Interop.PollEvent.POLLIN) == 0)
        {
            if ((pollFd.revents & (Interop.PollEvent.POLLERR | Interop.PollEvent.POLLHUP)) != 0)
            {
                throw new IOException(
                    $"SocketCAN interface '{_info.Name}' reported a poll error or hang-up; verify the interface is up.");
            }

            return false;
        }

        var buffer = new byte[72];
        nint bytesRead;
        do
        {
            bytesRead = SocketCanNative.read(_fd, buffer, (nuint)buffer.Length);
        }
        while (bytesRead < 0 && Marshal.GetLastWin32Error() == 4);

        if (bytesRead < 0)
        {
            var errno = Marshal.GetLastWin32Error();
            if (errno == 11 || errno == 115)
            {
                return false;
            }

            throw LinuxSocketCanTransport.MapNativeError(
                errno,
                $"SocketCAN read on interface '{_info.Name}'");
        }

        if (bytesRead == 0)
        {
            return false;
        }

        if (bytesRead != 16 && bytesRead != 72)
        {
            throw new IOException(
                $"SocketCAN read on interface '{_info.Name}' returned unexpected frame length {bytesRead}; " +
                "expected 16 (classic CAN) or 72 (CAN-FD) bytes.");
        }

        frame = ParseFrame(buffer, bytesRead == 72);
        return true;
    }

    /// <inheritdoc/>
    public void ClearReceiveBuffers()
    {
        ThrowIfDisposed();
        var drained = 0;
        while (drained < 100_000)
        {
            if (!TryReadFrame(0, out _))
            {
                return;
            }

            drained++;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _ = SocketCanNative.close(_fd);
    }

    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            throw new ObjectDisposedException(nameof(LinuxSocketCanSocket));
        }
    }

    private static SocketCanFrame ParseFrame(byte[] buffer, bool isFd)
    {
        var rawId = (uint)(buffer[0] | (buffer[1] << 8) | (buffer[2] << 16) | (buffer[3] << 24));
        var isExtended = (rawId & 0x80000000U) != 0;
        var isRemote = (rawId & 0x40000000U) != 0;
        var isError = (rawId & 0x20000000U) != 0;
        var maxLength = isFd ? 64 : 8;
        var length = Math.Min((int)buffer[4], maxLength);

        if (isError)
        {
            var errorClass = (int)(rawId & 0x1FFFFFFFU);
            var info = new CanErrorInfo();
            if ((errorClass & 0x200) != 0 && length >= 3)
            {
                info.TransmitErrorCount = buffer[9];
                info.ReceiveErrorCount = buffer[10];
            }

            return new SocketCanFrame(
                errorClass,
                Array.Empty<byte>(),
                isExtended: false,
                isRemote: false,
                isError: true,
                isFd: isFd,
                errorInfo: info);
        }

        var idMask = isExtended ? 0x1FFFFFFFU : 0x7FFU;
        var id = (int)(rawId & idMask);
        if (isRemote)
        {
            return new SocketCanFrame(
                id,
                new byte[length],
                isExtended: isExtended,
                isRemote: true,
                isError: false,
                isFd: false);
        }

        var payload = new byte[length];
        if (length > 0)
        {
            Buffer.BlockCopy(buffer, 8, payload, 0, length);
        }

        return new SocketCanFrame(
            id,
            payload,
            isExtended: isExtended,
            isRemote: false,
            isError: false,
            isFd: isFd);
    }
}

internal static class SocketCanNative
{
    [DllImport("libc", SetLastError = true)]
    public static extern int socket(int domain, int type, int protocol);

    [DllImport("libc", SetLastError = true)]
    public static extern int bind(int socket, IntPtr address, uint addressLength);

    [DllImport("libc", SetLastError = true)]
    public static extern int ioctl(int fd, nuint request, IntPtr argument);

    [DllImport("libc", SetLastError = true)]
    public static extern int setsockopt(int socket, int level, int optionName, ref int optionValue, uint optionLength);

    [DllImport("libc", SetLastError = true)]
    public static extern nint read(int fd, byte[] buffer, nuint count);

    [DllImport("libc", SetLastError = true)]
    public static extern nint write(int fd, byte[] buffer, nuint count);

    [DllImport("libc", SetLastError = true)]
    public static extern int close(int fd);
}
