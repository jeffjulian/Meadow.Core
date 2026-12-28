using System;
using System.IO;

namespace Meadow;

/// <summary>
/// Identifies the Arduino UNO Q Linux MPU board from device-tree data.
/// </summary>
internal static class ArduinoUnoQBoard
{
    internal const string Compatible = "arduino,imola";
    internal const string Model = "Arduino Uno Q";

    // Actual UNO Q firmware reports "Arduino UnoQ" (no space) in /proc/device-tree/model.
    private const string CompactModel = "Arduino UnoQ";
    private const string CompatiblePath = "/proc/device-tree/compatible";
    private const string ModelPath = "/proc/device-tree/model";

    /// <summary>
    /// Determines whether the supplied device-tree compatible string or model identifies an Arduino UNO Q.
    /// </summary>
    internal static bool IsArduinoUnoQ(string? compatible, string? model)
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
            }

            // A present compatible string is authoritative: near-miss tokens must not fall
            // back to the model check, even when the model contains "Arduino Uno Q".
            return false;
        }

        return !string.IsNullOrEmpty(model)
            && (model.Contains(Model, StringComparison.OrdinalIgnoreCase)
                || model.Contains(CompactModel, StringComparison.OrdinalIgnoreCase));
    }

    internal static string? ReadCompatible()
    {
        try
        {
            return File.Exists(CompatiblePath)
                ? File.ReadAllText(CompatiblePath)
                : null;
        }
        catch
        {
            return null;
        }
    }

    internal static string? ReadModel()
    {
        try
        {
            return File.Exists(ModelPath)
                ? File.ReadAllText(ModelPath)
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
        return IsArduinoUnoQ(ReadCompatible(), ReadModel());
    }
}
