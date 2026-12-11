using StanfordController.Core;
using StanfordController.Core.Protocol;
using StanfordController.Core.Simulation;

namespace StanfordController.Tests;

/// <summary>Wire formatting and parsing, protocol names, and the terminal's command reference.</summary>
public class ProtocolTests
{
    [Theory]
    [InlineData(1e-6, "0.000001000000")]
    [InlineData(2000, "2000.000000000000")]
    [InlineData(-2.5e-9, "-0.000000002500")]
    [InlineData(0, "0.000000000000")]
    public void TimesAreSentToThePicosecond(double seconds, string expected) => Assert.Equal(expected, Dg645Format.Time(seconds));

    [Theory]
    [InlineData(10000, "10000")]
    [InlineData(1.5, "1.5")]
    [InlineData(100e-6, "0.0001")]
    [InlineData(10e6, "10000000")]
    [InlineData(0.0000004, "0")] // below the 1 µHz resolution
    public void FrequenciesAreSentWithoutTrailingZeros(double hertz, string expected) => Assert.Equal(expected, Dg645Format.Frequency(hertz));

    [Theory]
    [InlineData(-0.8, "-0.80")]
    [InlineData(4, "4.00")]
    [InlineData(1.234, "1.23")]
    public void VoltsAreSentToTheHundredth(double volts, string expected) => Assert.Equal(expected, Dg645Format.Volts(volts));

    [Theory]
    [InlineData("1.500", "1.5")]
    [InlineData("2.000", "2")]
    [InlineData("0.0", "0")]
    [InlineData("100", "100")] // whole numbers keep their zeros
    [InlineData("-10.50", "-10.5")]
    public void TrailingZerosAreOnlyRemovedAfterTheDecimalPoint(string number, string expected) =>
        Assert.Equal(expected, Dg645Format.TrimZeros(number));

    [Fact]
    public void IntegersAreSentInTheInvariantCulture() => Assert.Equal("-42", Dg645Format.Integer(-42));

    [Theory]
    [InlineData("+0.000001000000", 1e-6)]
    [InlineData(" 1e3\r", 1000)]
    [InlineData("-2.5", -2.5)]
    public void RepliesAreParsedAsNumbers(string reply, double expected) => Assert.Equal(expected, Dg645Format.ParseDouble(reply), 1e-15);

    [Theory]
    [InlineData("42", 42)]
    [InlineData("  42 ", 42)]
    [InlineData("+1.0", 1)] // some firmware replies with a float for an integer
    [InlineData("1e3", 1000)]
    [InlineData("-7", -7)]
    public void IntegerRepliesAreParsed(string reply, long expected) => Assert.Equal(expected, Dg645Format.ParseLong(reply));

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("1.5")]
    public void RepliesThatAreNotIntegersAreRejected(string reply)
    {
        var error = Assert.Throws<FormatException>(() => Dg645Format.ParseLong(reply));
        Assert.Contains($"'{reply}'", error.Message);
    }

    [Fact]
    public void AReplyThatIsNotANumberSaysWhatArrived()
    {
        var error = Assert.Throws<FormatException>(() => Dg645Format.ParseDouble("ERR"));
        Assert.Contains("'ERR'", error.Message);
    }

    [Fact]
    public void AnIntegerTooLargeForTheSettingOverflows() =>
        Assert.Throws<OverflowException>(() => Dg645Format.ParseInt("3000000000"));

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", true)]
    [InlineData("+1.0", true)]
    [InlineData("2", true)]
    public void FlagsAreTrueWhenNotZero(string reply, bool expected) => Assert.Equal(expected, Dg645Format.ParseBool(reply));

    [Fact]
    public void EveryChoiceHasItsOwnName()
    {
        static void Distinct<T>(Func<T, string> describe) where T : struct, Enum
        {
            var names = Enum.GetValues<T>().Select(describe).ToList();
            Assert.All(names, name => Assert.False(string.IsNullOrWhiteSpace(name)));
            Assert.Equal(names.Count, names.Distinct().Count());
        }

        Distinct<TriggerSource>(Dg645Names.Describe);
        Distinct<InhibitMode>(Dg645Names.Describe);
        Distinct<OutputPolarity>(Dg645Names.Describe);
        Distinct<BurstT0Mode>(Dg645Names.Describe);
        Distinct<Timebase>(Dg645Names.Describe);
        Distinct<DisplayMode>(Dg645Names.Describe);
        Distinct<InterfaceSetting>(Dg645Names.Describe);
    }

    [Fact]
    public void AValueTheInstrumentShouldNotSendIsShownAsANumber()
    {
        Assert.Equal("99", Dg645Names.Describe((TriggerSource)99));
        Assert.Equal("42", Dg645Names.Describe((Timebase)42));
    }

    [Fact]
    public void OnlyTheOutputDisplaysSelectAnOutput()
    {
        var modes = Enum.GetValues<DisplayMode>().Where(Dg645Names.DisplayModeUsesOutputs).ToList();
        Assert.Equal([DisplayMode.ChannelOutputLevels, DisplayMode.ChannelOutputPolarity], modes);
    }

    [Fact]
    public void ChannelAndOutputListsMatchTheFrontPanel()
    {
        Assert.Equal([Dg645Channel.A, Dg645Channel.B, Dg645Channel.C, Dg645Channel.D, Dg645Channel.E, Dg645Channel.F, Dg645Channel.G, Dg645Channel.H],
            Dg645Names.DelayChannels);
        Assert.Equal(Enum.GetValues<Dg645Output>(), Dg645Names.Outputs);
        Assert.Contains(9600, Dg645Names.BaudRates);
        Assert.Equal(Dg645Names.BaudRates.Order(), Dg645Names.BaudRates);
    }

    [Fact]
    public void StatusRegisterTablesDescribeAllEightBits()
    {
        foreach (var table in new[] { Dg645Names.InstrumentStatusBits, Dg645Names.StandardEventBits, Dg645Names.StatusByteBits })
        {
            Assert.Equal(Enumerable.Range(0, 8), table.Select(b => b.Bit));
            Assert.All(table, bit => Assert.False(string.IsNullOrWhiteSpace(bit.Description)));
        }

        // The instrument status names follow the flags, bit for bit.
        Assert.Equal("PLL_UNLOCK", Dg645Names.InstrumentStatusBits[6].Name);
        Assert.Equal(InstrumentStatusFlags.PllUnlock, (InstrumentStatusFlags)(1 << 6));
        Assert.Equal("RB_UNLOCK", Dg645Names.InstrumentStatusBits[7].Name);
        Assert.Equal(InstrumentStatusFlags.RbUnlock, (InstrumentStatusFlags)(1 << 7));
    }

    [Theory]
    [InlineData(0, "No error")]
    [InlineData(10, "Illegal value")]
    [InlineData(111, "Undefined command")]
    [InlineData(254, "Too many errors")]
    [InlineData(999, "Unknown error 999")]
    public void ErrorCodesAreDescribed(int code, string expected) => Assert.Equal(expected, Dg645Names.DescribeError(code));

    [Fact]
    public void RejectionsNameTheCommandAndTheReason()
    {
        var rejected = new Dg645Exception("TSRC 9", 10);
        Assert.Equal("TSRC 9", rejected.Command);
        Assert.Equal(10, rejected.ErrorCode);
        Assert.Equal("Illegal value", rejected.ErrorDescription);
        Assert.Equal("The instrument rejected 'TSRC 9': Illegal value (error 10).", rejected.Message);

        var missing = new Dg645UnsupportedCommandException("PRES?1");
        Assert.Equal("PRES", missing.Mnemonic);
        Assert.Equal("PRES?1", missing.Command);
        Assert.Contains("PRES command", missing.Message);
    }

    [Theory]
    [InlineData("PRES?1", "PRES")]
    [InlineData("*IDN?", "*IDN")]
    [InlineData("  dlay 2,0,1e-6", "DLAY")]
    [InlineData("*rst", "*RST")]
    [InlineData("LERR?", "LERR")]
    [InlineData("DLAY? 2", "DLAY")]
    [InlineData("", "")]
    public void TheMnemonicIsTheCommandsName(string command, string expected) => Assert.Equal(expected, Dg645Client.Mnemonic(command));

    [Theory]
    [InlineData("*IDN?", false)]
    [InlineData("DLAY 2,0,1e-6", true)]
    [InlineData("TSRC?;TRAT?", false)]
    [InlineData("TSRC?;TRAT 100", true)]
    [InlineData("*RST", true)]
    [InlineData(" ; ", false)]
    [InlineData("", false)]
    public void ALineChangesTheInstrumentIfAnyPartIsNotAQuery(string line, bool expected) =>
        Assert.Equal(expected, Dg645Client.IsSetCommand(line));

    [Fact]
    public void TheCommandReferenceListsEachCommandOnce()
    {
        var mnemonics = CommandCatalog.All.Select(c => c.Mnemonic).ToList();
        Assert.Equal(mnemonics.Count, mnemonics.Distinct().Count());
        Assert.Equal("DLAY", new CommandInfo("DLAY(?) c{,d,t}", CommandCatalog.Delay, "", "").Mnemonic);

        string[] categories = [CommandCatalog.Common, CommandCatalog.Status, CommandCatalog.Trigger, CommandCatalog.Burst, CommandCatalog.Delay, CommandCatalog.Interface];
        Assert.All(CommandCatalog.All, c => Assert.Contains(c.Category, categories));
        Assert.All(CommandCatalog.All, c => Assert.False(string.IsNullOrWhiteSpace(c.Description)));
    }

    [Fact]
    public void EveryExampleIsForItsOwnCommand() =>
        Assert.All(CommandCatalog.All, c => Assert.Equal(c.Mnemonic, Dg645Client.Mnemonic(c.Example)));

    [Fact]
    public void EveryExampleRunsWithoutErrorOnTheSimulatedInstrument()
    {
        foreach (var command in CommandCatalog.All)
        {
            // A saved setup for *RCL 1, and single shot so *TRG is allowed.
            var simulator = new Dg645Simulator();
            simulator.Process("*SAV 1;TSRC 5");

            var replies = simulator.Process(command.Example);

            Assert.True(replies.Count == (command.Example.Contains('?') ? 1 : 0), $"'{command.Example}' gave {replies.Count} replies.");
            Assert.True(simulator.Process("LERR?") is ["0"], $"'{command.Example}' was rejected.");
        }
    }
}
