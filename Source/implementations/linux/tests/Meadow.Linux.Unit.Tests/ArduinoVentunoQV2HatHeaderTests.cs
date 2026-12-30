using Meadow;
using Meadow.Hardware;
using System;
using System.Collections.Generic;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoVentunoQV2HatHeaderTests
{
    private const string ValidCompatible = "arduino,monza";

    private static ArduinoVentunoQ CreatePlatform()
    {
        return new ArduinoVentunoQ(ValidCompatible, "Arduino Ventuno Q", null, null);
    }

    [Fact]
    public void HatHeader_Exposes_Verified_Constants_And_ReadOnly_Bluetooth_Conflict_Pins()
    {
        Assert.Equal(40, ArduinoVentunoQ.HatHeader.PinCount);
        Assert.False(ArduinoVentunoQ.HatHeader.MappingVerified);

        var conflicts = ArduinoVentunoQ.HatHeader.BluetoothUartConflictPins;
        Assert.Equal(new[] { 8, 10, 11, 36 }, new List<int>(conflicts).ToArray());
        Assert.True(conflicts is ICollection<int> collection && collection.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => ((ICollection<int>)conflicts).Add(99));
        Assert.Throws<NotSupportedException>(() => ((IList<int>)conflicts)[0] = 99);
        Assert.Equal(4, conflicts.Count);
    }

    [Fact]
    public void HatHeader_TryGetPin_Returns_False_For_All_Valid_Pins_And_Validates_Range()
    {
        for (var pinNumber = 1; pinNumber <= ArduinoVentunoQ.HatHeader.PinCount; pinNumber++)
        {
            Assert.False(ArduinoVentunoQ.HatHeader.TryGetPin(pinNumber, out var pin));
            Assert.Null(pin);
        }

        foreach (var invalid in new[] { int.MinValue, -1, 0, 41, 99, int.MaxValue })
        {
            var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
                ArduinoVentunoQ.HatHeader.TryGetPin(invalid, out _));
            Assert.Equal("pinNumber", exception.ParamName);
        }
    }

    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(36)]
    public void HatHeader_Bluetooth_Conflict_Pins_Are_Detected(int pinNumber)
    {
        Assert.True(ArduinoVentunoQ.HatHeader.IsBluetoothConflictPin(pinNumber));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(9)]
    [InlineData(12)]
    [InlineData(35)]
    [InlineData(37)]
    [InlineData(40)]
    public void HatHeader_Non_Conflict_Pins_Are_Not_Bluetooth_Conflicts(int pinNumber)
    {
        Assert.False(ArduinoVentunoQ.HatHeader.IsBluetoothConflictPin(pinNumber));
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(41)]
    [InlineData(int.MaxValue)]
    public void HatHeader_IsBluetoothConflictPin_Validates_Range(int pinNumber)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            ArduinoVentunoQ.HatHeader.IsBluetoothConflictPin(pinNumber));
        Assert.Equal("pinNumber", exception.ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(41)]
    [InlineData(99)]
    public void HatHeader_ValidateFunction_Validates_Pin_Range(int pinNumber)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            ArduinoVentunoQ.HatHeader.ValidateFunction(pinNumber, ArduinoVentunoQ.HatPinFunction.Gpio));
        Assert.Equal("pinNumber", exception.ParamName);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(13)]
    [InlineData(40)]
    public void HatHeader_ValidateFunction_Rejects_Undefined_Function_Enum(int pinNumber)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            ArduinoVentunoQ.HatHeader.ValidateFunction(pinNumber, (ArduinoVentunoQ.HatPinFunction)99));
        Assert.Equal("function", exception.ParamName);
    }

    [Theory]
    [InlineData(8, ArduinoVentunoQ.HatPinFunction.Gpio)]
    [InlineData(10, ArduinoVentunoQ.HatPinFunction.I2cSda)]
    [InlineData(11, ArduinoVentunoQ.HatPinFunction.SpiClock)]
    [InlineData(36, ArduinoVentunoQ.HatPinFunction.UartTx)]
    public void HatHeader_ValidateFunction_Rejects_Bluetooth_Conflict_Pins(
        int pinNumber,
        ArduinoVentunoQ.HatPinFunction function)
    {
        var exception = Assert.Throws<PlatformNotSupportedException>(() =>
            ArduinoVentunoQ.HatHeader.ValidateFunction(pinNumber, function));

        Assert.Contains("Bluetooth UART", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(pinNumber.ToString(), exception.Message, StringComparison.Ordinal);
        Assert.Contains("8, 10, 11, and 36", exception.Message, StringComparison.Ordinal);
        Assert.Contains(function.ToString(), exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, ArduinoVentunoQ.HatPinFunction.Gpio)]
    [InlineData(7, ArduinoVentunoQ.HatPinFunction.I2cScl)]
    [InlineData(20, ArduinoVentunoQ.HatPinFunction.SpiMosi)]
    [InlineData(40, ArduinoVentunoQ.HatPinFunction.UartRx)]
    public void HatHeader_ValidateFunction_Rejects_Unverified_Mapping(
        int pinNumber,
        ArduinoVentunoQ.HatPinFunction function)
    {
        var exception = Assert.Throws<PlatformNotSupportedException>(() =>
            ArduinoVentunoQ.HatHeader.ValidateFunction(pinNumber, function));

        Assert.Contains("has not been verified", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("guessed", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(pinNumber.ToString(), exception.Message, StringComparison.Ordinal);
        Assert.Contains(function.ToString(), exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("HAT8", 8)]
    [InlineData("hat_8", 8)]
    [InlineData("HAT-36", 36)]
    [InlineData("HAT 12", 12)]
    [InlineData("  hat 12  ", 12)]
    [InlineData("HAT40", 40)]
    [InlineData("hAt_1", 1)]
    public void HatHeader_TryParseHatPinName_Accepts_Supported_Aliases(string pinName, int expectedPin)
    {
        Assert.True(ArduinoVentunoQ.HatHeader.TryParseHatPinName(pinName, out var pinNumber));
        Assert.Equal(expectedPin, pinNumber);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("HAT")]
    [InlineData("HAT_")]
    [InlineData("HAT-")]
    [InlineData("HAT ")]
    [InlineData("HATx")]
    [InlineData("HAT8x")]
    [InlineData("8")]
    [InlineData("HAT--4")]
    [InlineData("HAT__4")]
    [InlineData("HAT_ 4")]
    [InlineData("HAT_4_")]
    [InlineData("HAT+4")]
    [InlineData("PIN8")]
    public void HatHeader_TryParseHatPinName_Rejects_Invalid_Aliases(string? pinName)
    {
        Assert.False(ArduinoVentunoQ.HatHeader.TryParseHatPinName(pinName!, out var pinNumber));
        Assert.Equal(0, pinNumber);
    }

    [Fact]
    public void Platform_GetPin_Validates_Hat_Aliases_With_Explicit_Errors()
    {
        var platform = CreatePlatform();

        var conflict = Assert.Throws<PlatformNotSupportedException>(() => platform.GetPin("HAT8"));
        Assert.Contains("Bluetooth UART", conflict.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("8", conflict.Message, StringComparison.Ordinal);
        Assert.Contains("verified", conflict.Message, StringComparison.OrdinalIgnoreCase);

        var conflictLower = Assert.Throws<PlatformNotSupportedException>(() => platform.GetPin("hat_36"));
        Assert.Contains("Bluetooth UART", conflictLower.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("36", conflictLower.Message, StringComparison.Ordinal);

        var unverified = Assert.Throws<PlatformNotSupportedException>(() => platform.GetPin("HAT1"));
        Assert.Contains("has not been verified", unverified.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("guessed", unverified.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("HAT", unverified.Message, StringComparison.OrdinalIgnoreCase);

        var unverifiedSeparated = Assert.Throws<PlatformNotSupportedException>(() => platform.GetPin("hat-12"));
        Assert.Contains("has not been verified", unverifiedSeparated.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("12", unverifiedSeparated.Message, StringComparison.Ordinal);

        foreach (var invalid in new[] { "HAT0", "HAT41", "HAT99" })
        {
            var outOfRange = Assert.Throws<ArgumentOutOfRangeException>(() => platform.GetPin(invalid));
            Assert.Equal("pinNumber", outOfRange.ParamName);
        }

        Assert.Throws<KeyNotFoundException>(() => platform.GetPin("HATx"));
        Assert.Throws<KeyNotFoundException>(() => platform.GetPin("HAT_"));
    }
}
