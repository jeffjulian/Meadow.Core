using System;
using System.IO;

namespace Meadow;

/// <summary>
/// Identifies the Arduino VENTUNO Q Linux MPU board from device-tree data.
/// </summary>
internal static class ArduinoVentunoQBoard
{
    internal const string Compatible = "arduino,monza";
    internal const string Model = "Arduino Ventuno Q";

    // The verified VENTUNO Q device-tree model is "Qualcomm Technologies, Inc. Monaco Monza addons".
    private const string CompactModel = "Ventuno Q";
    private const string DeviceTreeModelToken = "Monaco Monza";

    /// <summary>
    /// Environment variable that points to a host-provided device-tree directory when the
    /// standard <c>/proc/device-tree</c> path is not visible (for example inside a container
    /// where Docker masks <c>/sys/firmware</c> with a tmpfs).
    /// </summary>
    internal const string DeviceTreePathEnvironmentVariable = "MEADOW_DEVICETREE_PATH";

    private const string DefaultDeviceTreePath = "/proc/device-tree";

    /// <summary>
    /// Determines whether the supplied device-tree compatible string or model identifies an Arduino VENTUNO Q.
    /// </summary>
    internal static bool IsArduinoVentunoQ(string? compatible, string? model)
    {
        if (!string.IsNullOrEmpty(compatible))
        {
            var tokens = compatible.Split('\0', StringSplitOptions.RemoveEmptyEntries);

            foreach (var token in tokens)
            {
                if (string.Equals(token, Compatible, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                // UNO Q's board token is never a VENTUNO Q identity, even if a malformed
                // device tree pairs it with a VENTUNO-like model string.
                if (string.Equals(token, "arduino,imola", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            // A present compatible string is authoritative: near-miss tokens must not fall
            // back to the model check, even when the model contains "Ventuno Q".
            return false;
        }

        if (string.IsNullOrEmpty(model))
        {
            return false;
        }

        return model.Contains(Model, StringComparison.OrdinalIgnoreCase)
            || model.Contains(CompactModel, StringComparison.OrdinalIgnoreCase)
            || model.Contains(DeviceTreeModelToken, StringComparison.OrdinalIgnoreCase);
    }

    internal static string? ReadCompatible()
    {
        return ReadDeviceTreeText("compatible");
    }

    internal static string? ReadModel()
    {
        return ReadDeviceTreeText("model");
    }

    internal static string DeviceTreeDirectory
    {
        get
        {
            var overridePath = Environment.GetEnvironmentVariable(DeviceTreePathEnvironmentVariable);
            return string.IsNullOrWhiteSpace(overridePath) ? DefaultDeviceTreePath : overridePath;
        }
    }

    private static string? ReadDeviceTreeText(string fileName)
    {
        try
        {
            var path = Path.Combine(DeviceTreeDirectory, fileName);
            return File.Exists(path)
                ? File.ReadAllText(path)
                : null;
        }
        catch
        {
            return null;
        }
    }

    internal static (string? Compatible, string? Model) ReadBoardIdentity()
    {
        return (ReadCompatible(), ReadModel());
    }

    internal static bool IsCurrentBoard()
    {
        return IsArduinoVentunoQ(ReadCompatible(), ReadModel());
    }
}
