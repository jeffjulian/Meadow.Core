using Meadow.Hardware;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using RTI = System.Runtime.InteropServices.RuntimeInformation;

namespace Meadow;

/// <summary>
/// Represents device information specific to a Linux-based platform.
/// </summary>
public class LinuxDeviceInfo : IDeviceInformation
{
    private Dictionary<string, string> _osInfo = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public string DeviceName { get; set; }
    /// <inheritdoc/>
    public virtual MeadowPlatform Platform { get; }
    /// <inheritdoc/>
    public string UniqueID { get; private set; }
    /// <inheritdoc/>
    public virtual string Model => _osInfo["PRETTY_NAME"];
    /// <inheritdoc/>
    public string OSVersion => _osInfo["VERSION"];
    /// <inheritdoc/>
    public string ProcessorType { get; private set; } = "Unknown";
    /// <inheritdoc/>
    public string ProcessorSerialNumber => "Unknown";
    /// <inheritdoc/>
    public string CoprocessorType => "None";
    /// <inheritdoc/>
    public string? CoprocessorOSVersion => null;

    internal LinuxDeviceInfo(bool loadHostInfo = true)
    {
        if (!loadHostInfo)
        {
            Platform = MeadowPlatform.EmbeddedLinux;
            UniqueID = string.Empty;
            DeviceName = string.Empty;
            _osInfo["PRETTY_NAME"] = "Unknown";
            _osInfo["VERSION"] = "Unknown";
            return;
        }

        Platform = RTI.ProcessArchitecture switch
        {
            Architecture.Arm => MeadowPlatform.EmbeddedLinux,
            Architecture.Arm64 => MeadowPlatform.EmbeddedLinux,
            _ => MeadowPlatform.DesktopLinux
        };

        // On systemd hosts /var/lib/dbus/machine-id is often a symlink to /etc/machine-id,
        // and minimal containers can omit the dbus path or leave /etc/machine-id empty.
        UniqueID = ReadTrimmedFile("/var/lib/dbus/machine-id")
            ?? ReadTrimmedFile("/etc/machine-id")
            ?? string.Empty;
        DeviceName = ReadTrimmedFile("/etc/hostname") ?? Environment.MachineName;

        GetOsInfo();
        GetCpuInfo();
    }

    private static string? ReadTrimmedFile(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var value = File.ReadAllText(path).Trim();
            return value.Length == 0 ? null : value;
        }
        catch
        {
            return null;
        }
    }

    private void GetOsInfo()
    {
        var content = ReadTrimmedFile("/etc/os-release");
        if (content == null)
        {
            _osInfo["PRETTY_NAME"] = "Unknown";
            _osInfo["VERSION"] = "Unknown";
            return;
        }

        var lines = content.Split('\n');
        foreach (var line in lines)
        {
            var items = line.Split('=', StringSplitOptions.RemoveEmptyEntries);
            if (items.Length == 2)
            {
                _osInfo.Add(
                    items[0].Trim(),
                    items[1].Replace("\"", string.Empty).Trim());
            }
        }

        if (!_osInfo.ContainsKey("PRETTY_NAME"))
        {
            _osInfo["PRETTY_NAME"] = "Unknown";
        }

        if (!_osInfo.ContainsKey("VERSION"))
        {
            _osInfo["VERSION"] = "Unknown";
        }
    }

    private void GetCpuInfo()
    {
        try
        {
            using var reader = File.OpenText("/proc/cpuinfo");

            var done = false;

            while (!reader.EndOfStream)
            {
                var line = reader.ReadLine();
                if (line != null)
                {
                    var items = line.Split(':', StringSplitOptions.RemoveEmptyEntries);
                    if (items.Length == 2)
                    {
                        switch (items[0].Trim())
                        {
                            case "model name":
                                ProcessorType = items[1].Trim();
                                done = true;
                                break;
                        }
                    }
                }
                if (done) break;
            }
        }
        catch
        {
            ProcessorType = "Unknown";
        }
    }
}

/// <summary>
/// Represents device information for an Arduino UNO Q Linux MPU.
/// </summary>
public class ArduinoUnoQDeviceInfo : LinuxDeviceInfo
{
    internal ArduinoUnoQDeviceInfo(bool loadHostInfo = true)
        : base(loadHostInfo)
    {
    }

    /// <inheritdoc/>
    public override string Model => ArduinoUnoQBoard.Model;

    /// <inheritdoc/>
    public override MeadowPlatform Platform => MeadowPlatform.EmbeddedLinux;
}

/// <summary>
/// Represents device information for an Arduino VENTUNO Q Linux MPU.
/// </summary>
public class ArduinoVentunoQDeviceInfo : LinuxDeviceInfo
{
    internal ArduinoVentunoQDeviceInfo(bool loadHostInfo = true)
        : base(loadHostInfo)
    {
    }

    /// <inheritdoc/>
    public override string Model => ArduinoVentunoQBoard.Model;

    /// <inheritdoc/>
    public override MeadowPlatform Platform => MeadowPlatform.EmbeddedLinux;
}
