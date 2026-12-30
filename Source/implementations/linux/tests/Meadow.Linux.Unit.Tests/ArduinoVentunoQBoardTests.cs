using Meadow;
using System;
using System.IO;
using Xunit;

namespace M4L.Unit.Tests;

[Collection("DeviceTreeEnvironment")]
public class ArduinoVentunoQBoardTests
{
    [Fact]
    public void Recognizes_Exact_Arduino_Monza_Compatible_Token()
    {
        var compatible = string.Join("\0", new[] { "arduino,monza", "qcom,monaco-monza", "qcom,qcs8300" });

        Assert.True(ArduinoVentunoQBoard.IsArduinoVentunoQ(compatible, "Arduino Ventuno Q"));
        Assert.True(ArduinoVentunoQBoard.IsArduinoVentunoQ(compatible, "Something Else"));
    }

    [Fact]
    public void Compatible_Token_Match_Is_CaseInsensitive_And_Wins_Over_Model()
    {
        var compatible = string.Join("\0", new[] { "ARDUINO,MONZA", "qcom,qcs8300" });

        Assert.True(ArduinoVentunoQBoard.IsArduinoVentunoQ(compatible, "Something Else"));
        Assert.True(ArduinoVentunoQBoard.IsArduinoVentunoQ("Arduino,Monza", "Raspberry Pi 4 Model B"));
    }

    [Fact]
    public void Falls_Back_To_Model_Name_Only_When_Compatible_Is_Missing_Or_Empty()
    {
        Assert.True(ArduinoVentunoQBoard.IsArduinoVentunoQ(null, "Arduino Ventuno Q"));
        Assert.True(ArduinoVentunoQBoard.IsArduinoVentunoQ(null, "Qualcomm Technologies, Inc. Monaco Monza addons"));
        Assert.True(ArduinoVentunoQBoard.IsArduinoVentunoQ(string.Empty, "Arduino Ventuno Q Rev2"));
        Assert.True(ArduinoVentunoQBoard.IsArduinoVentunoQ(string.Empty, "VENTUNO Q"));
        Assert.True(ArduinoVentunoQBoard.IsArduinoVentunoQ(string.Empty, "Ventuno Q"));
        Assert.False(ArduinoVentunoQBoard.IsArduinoVentunoQ(null, "Raspberry Pi 4 Model B"));
        Assert.False(ArduinoVentunoQBoard.IsArduinoVentunoQ(string.Empty, "Something Else"));
    }

    [Fact]
    public void Falls_Back_To_Compact_Model_Name_With_Trailing_Nul()
    {
        const string hardwareModel = "Arduino Ventuno Q\0";

        Assert.True(ArduinoVentunoQBoard.IsArduinoVentunoQ(null, hardwareModel));
        Assert.True(ArduinoVentunoQBoard.IsArduinoVentunoQ(string.Empty, hardwareModel));
        Assert.True(ArduinoVentunoQBoard.IsArduinoVentunoQ(null, "Arduino Ventuno Q"));
        Assert.True(ArduinoVentunoQBoard.IsArduinoVentunoQ(string.Empty, "ARDUINO VENTUNO Q"));
        Assert.False(ArduinoVentunoQBoard.IsArduinoVentunoQ("some,other,board", hardwareModel));
    }

    [Fact]
    public void Present_Compatible_Conflicting_With_Model_Is_Rejected()
    {
        Assert.False(ArduinoVentunoQBoard.IsArduinoVentunoQ("some,other,board", "Arduino Ventuno Q"));
        Assert.False(ArduinoVentunoQBoard.IsArduinoVentunoQ(string.Join("\0", new[] { "raspberrypi,4-model-b", "brcm,bcm2711" }), "Arduino Ventuno Q"));
        Assert.False(ArduinoVentunoQBoard.IsArduinoVentunoQ("\0", "Arduino Ventuno Q"));
    }

    [Fact]
    public void UnoQ_Compatible_Is_Rejected_Even_With_Ventuno_Model()
    {
        Assert.False(ArduinoVentunoQBoard.IsArduinoVentunoQ("arduino,imola", "Arduino Ventuno Q"));
    }

    [Fact]
    public void Rejects_Near_Miss_Compatible_Tokens()
    {
        Assert.False(ArduinoVentunoQBoard.IsArduinoVentunoQ(string.Join("\0", new[] { "arduino,monza-extra" }), "Arduino Ventuno Q"));
        Assert.False(ArduinoVentunoQBoard.IsArduinoVentunoQ("notarduino,monza", "Arduino Ventuno Q"));
        Assert.False(ArduinoVentunoQBoard.IsArduinoVentunoQ("arduino,monza-extra\0unrelated,board", "Arduino Ventuno Q"));
    }

    [Fact]
    public void Rejects_Non_VentunoQ_Boards()
    {
        var piCompatible = string.Join("\0", new[] { "raspberrypi,4-model-b", "brcm,bcm2711" });

        Assert.False(ArduinoVentunoQBoard.IsArduinoVentunoQ(piCompatible, "Raspberry Pi 4 Model B"));
        Assert.False(ArduinoVentunoQBoard.IsArduinoVentunoQ(null, null));
        Assert.False(ArduinoVentunoQBoard.IsArduinoVentunoQ(string.Empty, string.Empty));
    }

    [Fact]
    public void Reads_Board_Identity_From_DeviceTree_Path_Override()
    {
        var directory = Path.Combine(Path.GetTempPath(), "meadow-ventuno-board-" + Guid.NewGuid().ToString("N"));
        var compatible = string.Join("\0", new[] { "arduino,monza", "qcom,monaco-monza", "qcom,qcs8300" });
        var model = "Qualcomm Technologies, Inc. Monaco Monza addons\0";
        var variable = ArduinoVentunoQBoard.DeviceTreePathEnvironmentVariable;
        var original = Environment.GetEnvironmentVariable(variable);

        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "compatible"), compatible);
            File.WriteAllText(Path.Combine(directory, "model"), model);

            lock (typeof(ArduinoVentunoQBoard))
            {
                Environment.SetEnvironmentVariable(variable, directory);

                Assert.Equal(directory, ArduinoVentunoQBoard.DeviceTreeDirectory);
                Assert.Equal(compatible, ArduinoVentunoQBoard.ReadCompatible());
                Assert.Equal(model, ArduinoVentunoQBoard.ReadModel());
                Assert.True(ArduinoVentunoQBoard.IsCurrentBoard());
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, original);
            Directory.Delete(directory, recursive: true);
        }
    }
}