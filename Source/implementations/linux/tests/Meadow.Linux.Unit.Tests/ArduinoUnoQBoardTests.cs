using Meadow;
using System;
using System.IO;
using Xunit;

namespace M4L.Unit.Tests;

[Collection("DeviceTreeEnvironment")]
public class ArduinoUnoQBoardTests
{
    [Fact]
    public void Recognizes_Exact_Arduino_Imola_Compatible_Token()
    {
        var compatible = string.Join("\0", new[] { "arduino,imola", "qcom,qrb2210", "qcom,qcm2290" });

        Assert.True(ArduinoUnoQBoard.IsArduinoUnoQ(compatible, "Arduino Uno Q"));
        Assert.True(ArduinoUnoQBoard.IsArduinoUnoQ(compatible, "Something Else"));
    }

    [Fact]
    public void Compatible_Token_Match_Is_CaseInsensitive_And_Wins_Over_Model()
    {
        var compatible = string.Join("\0", new[] { "ARDUINO,IMOLA", "qcom,qrb2210" });

        Assert.True(ArduinoUnoQBoard.IsArduinoUnoQ(compatible, "Something Else"));
        Assert.True(ArduinoUnoQBoard.IsArduinoUnoQ("Arduino,Imola", "Raspberry Pi 4 Model B"));
    }

    [Fact]
    public void Falls_Back_To_Model_Name_Only_When_Compatible_Is_Missing_Or_Empty()
    {
        Assert.True(ArduinoUnoQBoard.IsArduinoUnoQ(null, "Arduino Uno Q"));
        Assert.True(ArduinoUnoQBoard.IsArduinoUnoQ(null, "arduino uno q rev2"));
        Assert.True(ArduinoUnoQBoard.IsArduinoUnoQ(string.Empty, "Arduino Uno Q Rev2"));
        Assert.True(ArduinoUnoQBoard.IsArduinoUnoQ(string.Empty, "ARDUINO UNO Q"));
        Assert.False(ArduinoUnoQBoard.IsArduinoUnoQ(null, "Raspberry Pi 4 Model B"));
        Assert.False(ArduinoUnoQBoard.IsArduinoUnoQ(string.Empty, "Something Else"));
    }

    [Fact]
    public void Falls_Back_To_Compact_Model_Name_With_Trailing_Nul()
    {
        const string hardwareModel = "Arduino UnoQ\0";

        Assert.True(ArduinoUnoQBoard.IsArduinoUnoQ(null, hardwareModel));
        Assert.True(ArduinoUnoQBoard.IsArduinoUnoQ(string.Empty, hardwareModel));
        Assert.True(ArduinoUnoQBoard.IsArduinoUnoQ(null, "Arduino UnoQ"));
        Assert.True(ArduinoUnoQBoard.IsArduinoUnoQ(string.Empty, "ARDUINO UNOQ"));
        Assert.False(ArduinoUnoQBoard.IsArduinoUnoQ("some,other,board", hardwareModel));
    }

    [Fact]
    public void Present_Compatible_Conflicting_With_Model_Is_Rejected()
    {
        Assert.False(ArduinoUnoQBoard.IsArduinoUnoQ("some,other,board", "Arduino Uno Q"));
        Assert.False(ArduinoUnoQBoard.IsArduinoUnoQ(string.Join("\0", new[] { "raspberrypi,4-model-b", "brcm,bcm2711" }), "Arduino Uno Q"));
        Assert.False(ArduinoUnoQBoard.IsArduinoUnoQ("\0", "Arduino Uno Q"));
    }

    [Fact]
    public void Rejects_Near_Miss_Compatible_Tokens()
    {
        Assert.False(ArduinoUnoQBoard.IsArduinoUnoQ(string.Join("\0", new[] { "arduino,imola-extra" }), "Arduino Uno Q"));
        Assert.False(ArduinoUnoQBoard.IsArduinoUnoQ("notarduino,imola", "Arduino Uno Q"));
        Assert.False(ArduinoUnoQBoard.IsArduinoUnoQ("arduino,imola-extra\0unrelated,board", "Arduino Uno Q"));
    }

    [Fact]
    public void Rejects_Non_UnoQ_Boards()
    {
        var piCompatible = string.Join("\0", new[] { "raspberrypi,4-model-b", "brcm,bcm2711" });

        Assert.False(ArduinoUnoQBoard.IsArduinoUnoQ(piCompatible, "Raspberry Pi 4 Model B"));
        Assert.False(ArduinoUnoQBoard.IsArduinoUnoQ(null, null));
        Assert.False(ArduinoUnoQBoard.IsArduinoUnoQ(string.Empty, string.Empty));
    }

    [Fact]
    public void Reads_Board_Identity_From_DeviceTree_Path_Override()
    {
        var directory = Path.Combine(Path.GetTempPath(), "meadow-unoq-board-" + Guid.NewGuid().ToString("N"));
        var compatible = string.Join("\0", new[] { "arduino,imola", "qcom,qrb2210", "qcom,qcm2290" });
        var model = "Arduino UnoQ\0";
        var variable = ArduinoUnoQBoard.DeviceTreePathEnvironmentVariable;
        var original = Environment.GetEnvironmentVariable(variable);

        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "compatible"), compatible);
            File.WriteAllText(Path.Combine(directory, "model"), model);

            lock (typeof(ArduinoUnoQBoard))
            {
                Environment.SetEnvironmentVariable(variable, directory);

                Assert.Equal(directory, ArduinoUnoQBoard.DeviceTreeDirectory);
                Assert.Equal(compatible, ArduinoUnoQBoard.ReadCompatible());
                Assert.Equal(model, ArduinoUnoQBoard.ReadModel());
                Assert.True(ArduinoUnoQBoard.IsCurrentBoard());
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, original);
            Directory.Delete(directory, recursive: true);
        }
    }
}
