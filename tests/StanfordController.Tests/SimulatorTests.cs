using System.Globalization;
using StanfordController.Core.Protocol;
using StanfordController.Core.Simulation;

namespace StanfordController.Tests;

/// <summary>
/// The simulated DG645 on its own, line by line. Every other test drives the program through it, so its validation and
/// replies have to behave like the instrument's.
/// </summary>
public class SimulatorTests
{
    private static string Ask(Dg645Simulator simulator, string query) => Assert.Single(simulator.Process(query));

    private static int NextError(Dg645Simulator simulator) => int.Parse(Ask(simulator, "LERR?"), CultureInfo.InvariantCulture);

    /// <summary>Sends a set command, which never replies, and checks the error it leaves (0 for none).</summary>
    private static void Send(Dg645Simulator simulator, string command, int expectedError = 0)
    {
        Assert.Empty(simulator.Process(command));
        Assert.Equal(expectedError, NextError(simulator));
        Assert.Equal(0, NextError(simulator));
    }

    [Fact]
    public void ItStartsWithTheFactoryDefaults()
    {
        var simulator = new Dg645Simulator();

        Assert.Equal(simulator.Identity, Ask(simulator, "*IDN?"));
        Assert.Equal("0", Ask(simulator, "TSRC?"));
        Assert.Equal("+10000.000000", Ask(simulator, "TRAT?"));
        Assert.Equal("+1.00", Ask(simulator, "TLVL?"));
        Assert.Equal("10", Ask(simulator, "BURC?"));
        Assert.Equal("0", Ask(simulator, "BURM?"));
        Assert.Equal("0,+0.000000000000", Ask(simulator, "DLAY?2"));
        Assert.Equal("0,+0.000000001000", Ask(simulator, "DLAY?3"));
        Assert.Equal("+2.50", Ask(simulator, "LAMP?1"));
        Assert.Equal("+0.00", Ask(simulator, "LOFF?1"));
        Assert.Equal("1", Ask(simulator, "LPOL?1"));
        Assert.Equal(simulator.MacAddress, Ask(simulator, "EMAC?"));
        Assert.Equal("0", Ask(simulator, "TIMB?"));
        Assert.Equal("11,2", Ask(simulator, "DISP?"));
        Assert.Equal(0, NextError(simulator));
    }

    [Theory]
    [InlineData("*IDN", 113)] // a query sent as a set command
    [InlineData("*RST?", 112)] // a set command sent as a query
    [InlineData("FOO 1", 111)]
    [InlineData("1234", 111)]
    [InlineData("TSRC 7", 10)]
    [InlineData("TSRC x", 120)]
    [InlineData("TSRC", 116)]
    [InlineData("TRAT abc", 118)]
    [InlineData("TRAT 20e6", 10)]
    [InlineData("TLVL 3.6", 10)]
    [InlineData("BURP 50e-9", 10)]
    [InlineData("BURC 0", 10)]
    [InlineData("DLAY 2,0", 116)]
    [InlineData("DLAY 2,0,1e-6,5", 115)]
    [InlineData("DLAY 0,0,1e-6", 10)] // T0 cannot be moved
    [InlineData("DLAY 1,0,1e-6", 10)] // nor T1
    [InlineData("DLAY 2,2,1e-6", 13)] // linked to itself
    [InlineData("DLAY 2,1,1e-6", 13)] // T1 is not a reference
    [InlineData("DLAY 2,0,-1e-6", 12)] // before T0
    [InlineData("DLAY 2,0,2001", 10)]
    [InlineData("LINK 0,2", 10)]
    [InlineData("SPDL 0,1", 10)]
    [InlineData("PHAS 0,0", 10)] // the trigger input has no phase
    [InlineData("PHAS 1,1", 10)] // a phase must be below the prescale factor (1)
    [InlineData("PRES 1,0", 10)]
    [InlineData("PRES 5,2", 10)]
    [InlineData("LAMP 1,6", 10)]
    [InlineData("LAMP 1,0.2", 10)]
    [InlineData("LOFF 1,3", 10)]
    [InlineData("LPOL 1,2", 10)]
    [InlineData("LPOL 5,1", 10)]
    [InlineData("IFCF 1,1234", 10)] // not a baud rate
    [InlineData("IFCF 3,31", 10)] // GPIB addresses are 0-30
    [InlineData("IFCF 3,x", 120)]
    [InlineData("IFCF 4,2", 10)]
    [InlineData("IFCF 11,300.1.1.1", 10)]
    [InlineData("IFCF 11,::1", 10)] // IPv6
    [InlineData("IFCF 14,1", 10)]
    [InlineData("IFRS 3", 10)]
    [InlineData("DISP 15,2", 10)]
    [InlineData("*SAV 0", 10)]
    [InlineData("*SAV 10", 10)]
    [InlineData("*RCL 3", 14)] // nothing saved there
    [InlineData("*TRG", 11)] // only in the single-shot modes
    [InlineData("*ESE 256", 10)]
    [InlineData("INSE -1", 10)]
    public void BadCommandsLeaveTheInstrumentsErrorCode(string command, int error)
    {
        var simulator = new Dg645Simulator();
        Send(simulator, command, error);
    }

    [Fact]
    public void ARejectedDelayLeavesTheChannelAsItWas()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "DLAY 2,0,1e-6");

        Send(simulator, "DLAY 2,0,-1e-6", 12);
        Send(simulator, "DLAY 2,2,5e-6", 13);

        Assert.Equal("0,+0.000001000000", Ask(simulator, "DLAY?2"));
    }

    [Fact]
    public void LinksThatFormALoopAreRejected()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "DLAY 3,2,1e-9"); // B = A + 1 ns
        Send(simulator, "DLAY 4,3,1e-9"); // C = B + 1 ns

        Send(simulator, "DLAY 2,4,1e-9", 13); // A = C + 1 ns would loop
        Send(simulator, "LINK 2,3", 13);

        Assert.Equal("0", Ask(simulator, "LINK?2"));
    }

    [Fact]
    public void AChannelCannotEndUpLaterThan2000Seconds()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "DLAY 2,0,1500");
        Send(simulator, "DLAY 3,2,500");

        Send(simulator, "DLAY 3,2,501", 12);

        // Moving A later would push B, which follows it, past the limit.
        Send(simulator, "DLAY 2,0,1501", 12);
        Assert.Equal("0,+1500.000000000000", Ask(simulator, "DLAY?2"));
    }

    [Fact]
    public void ANegativeDelayIsAllowedWhileTheChannelStaysAfterT0()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "DLAY 2,0,10e-9");
        Send(simulator, "DLAY 4,2,-5e-9"); // C = A - 5 ns = T0 + 5 ns

        Assert.Equal("2,-0.000000005000", Ask(simulator, "DLAY?4"));
        Assert.True(simulator.TryGetAbsolute(4, out var seconds));
        Assert.Equal(5e-9, seconds, 1e-18);

        // Moving A earlier than 5 ns would put C before T0.
        Send(simulator, "DLAY 2,0,4e-9", 12);
    }

    [Fact]
    public void DelaysAreKeptTo5Picoseconds()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "DLAY 2,0,0.000000000012");

        Assert.Equal("0,+0.000000000010", Ask(simulator, "DLAY?2"));
    }

    [Fact]
    public void TimeFromT0FollowsTheChainOfReferences()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "DLAY 2,0,1e-6");
        Send(simulator, "DLAY 3,2,250e-9");
        Send(simulator, "DLAY 5,3,1e-6");

        Assert.True(simulator.TryGetAbsolute(0, out var t0));
        Assert.Equal(0, t0);
        Assert.True(simulator.TryGetAbsolute(5, out var d));
        Assert.Equal(2.25e-6, d, 1e-15);
    }

    [Fact]
    public void LinkKeepsTheDelayAndChangesTheReference()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "DLAY 2,0,1e-6");
        Send(simulator, "DLAY 4,0,2e-9");

        Send(simulator, "LINK 4,2");

        Assert.Equal("2", Ask(simulator, "LINK?4"));
        Assert.Equal("2,+0.000000002000", Ask(simulator, "DLAY?4"));
        Assert.True(simulator.TryGetAbsolute(4, out var seconds));
        Assert.Equal(1.002e-6, seconds, 1e-15);
    }

    [Fact]
    public void QueriesAcceptASpaceLowerCaseAndSeveralCommandsOnALine()
    {
        var simulator = new Dg645Simulator();

        Assert.Equal(Ask(simulator, "DLAY?3"), Ask(simulator, "DLAY? 3"));
        Assert.Equal("0", Ask(simulator, "tsrc?"));
        Assert.Equal(["5", simulator.Identity], simulator.Process("TSRC 5;TSRC?;*IDN?"));
        Assert.Equal(["5"], simulator.Process(" ; TSRC? ;; "));
        Assert.Equal(0, NextError(simulator));
    }

    [Fact]
    public void ACommandFailingPartWayThroughALineDoesNotStopTheRest()
    {
        var simulator = new Dg645Simulator();

        Assert.Equal(["5"], simulator.Process("TSRC 9;TSRC 5;TSRC?"));

        Assert.Equal(10, NextError(simulator));
        Assert.Equal(0, NextError(simulator));
    }

    [Fact]
    public void TheErrorQueueHoldsTwentyAndSaysWhenItOverflowed()
    {
        var simulator = new Dg645Simulator();
        for (var i = 0; i < 25; i++)
        {
            simulator.Process("FOO");
        }

        var errors = new List<int>();
        for (var code = NextError(simulator); code != 0; code = NextError(simulator))
        {
            errors.Add(code);
        }

        Assert.Equal(20, errors.Count);
        Assert.All(errors.Take(19), code => Assert.Equal(111, code));
        Assert.Equal(254, errors[^1]);
    }

    [Fact]
    public void ClearStatusEmptiesTheErrorQueueAndRegisters()
    {
        var simulator = new Dg645Simulator();
        simulator.Process("TSRC 5");
        simulator.Process("FOO");
        simulator.RaiseStatus(InstrumentStatusFlags.PllUnlock);

        Send(simulator, "*CLS");

        Assert.Equal("0", Ask(simulator, "INSR?"));
        Assert.Equal("0", Ask(simulator, "*ESR?"));
    }

    [Fact]
    public void ErrorsSetTheStandardEventRegisterByKind()
    {
        var simulator = new Dg645Simulator();
        Assert.Equal(((int)StandardEventFlags.PowerOn).ToString(CultureInfo.InvariantCulture), Ask(simulator, "*ESR?"));
        Assert.Equal("0", Ask(simulator, "*ESR?")); // reading clears it

        simulator.Process("FOO"); // command error
        simulator.Process("TSRC 9"); // execution error
        simulator.Process("*OPC");

        var expected = StandardEventFlags.CommandError | StandardEventFlags.ExecutionError | StandardEventFlags.OperationComplete;
        Assert.Equal(((int)expected).ToString(CultureInfo.InvariantCulture), Ask(simulator, "*ESR?"));
    }

    [Fact]
    public void TheStatusByteSummarisesTheEnabledRegisters()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "*CLS");
        Send(simulator, "TSRC 5");
        Send(simulator, "INSE 1");
        Send(simulator, "*TRG");

        Assert.Equal("1", Ask(simulator, "*STB?"));

        Send(simulator, "*SRE 1");
        Assert.Equal("65", Ask(simulator, "*STB?")); // INSB + MSS

        Send(simulator, "*ESE 32");
        simulator.Process("FOO");
        Assert.Equal("97", Ask(simulator, "*STB?")); // INSB + ESB + MSS
        Assert.Equal("1", Ask(simulator, "*SRE?"));
        Assert.Equal("32", Ask(simulator, "*ESE?"));
    }

    [Fact]
    public void InternalTriggersKeepTheStatusRegisterFillingUnlessInhibited()
    {
        var simulator = new Dg645Simulator();

        Assert.Equal("5", Ask(simulator, "INSR?")); // TRIG + END_OF_DELAY

        Send(simulator, "BURM 1");
        Assert.Equal("13", Ask(simulator, "INSR?")); // and END_OF_BURST

        Send(simulator, "INHB 1");
        Assert.Equal("0", Ask(simulator, "INSR?"));

        Send(simulator, "INHB 0");
        Send(simulator, "BURM 0");
        Send(simulator, "TSRC 6");
        Assert.Equal("5", Ask(simulator, "INSR?"));

        Send(simulator, "TSRC 1");
        Assert.Equal("0", Ask(simulator, "INSR?")); // external: nothing until an edge arrives
    }

    [Fact]
    public void AnExternalEdgeOnlyCountsInTheExternalModes()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "TSRC 5");
        simulator.ExternalTrigger();
        Assert.Equal("0", Ask(simulator, "INSR?"));

        Send(simulator, "TSRC 2");
        simulator.ExternalTrigger();
        Assert.Equal("5", Ask(simulator, "INSR?"));

        Send(simulator, "TSRC 4"); // single shot, falling: not armed yet
        simulator.ExternalTrigger();
        Assert.Equal("0", Ask(simulator, "INSR?"));
        Assert.False(simulator.IsArmed);
    }

    [Fact]
    public void ResetAndRecallCancelAnArmedSingleShot()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "*SAV 1");
        Send(simulator, "TSRC 3");
        Send(simulator, "*TRG");
        Assert.True(simulator.IsArmed);

        Send(simulator, "*RCL 1");
        Assert.False(simulator.IsArmed);

        Send(simulator, "TSRC 3");
        Send(simulator, "*TRG");
        Send(simulator, "*RST");
        Assert.False(simulator.IsArmed);
        Assert.Equal("0", Ask(simulator, "TSRC?"));
    }

    [Fact]
    public void FaultsRaisedByTheHardwareAreReportedOnce()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "TSRC 5");

        simulator.RaiseStatus(InstrumentStatusFlags.PllUnlock | InstrumentStatusFlags.RbUnlock);

        Assert.Equal("192", Ask(simulator, "INSR?"));
        Assert.Equal("0", Ask(simulator, "INSR?"));
    }

    [Fact]
    public void SavedSetupsAreCopiesThatSurviveLaterChanges()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "TRAT 500");
        Send(simulator, "DLAY 2,0,1e-6");
        Send(simulator, "*SAV 3");

        Send(simulator, "*RST");
        Assert.Equal("+10000.000000", Ask(simulator, "TRAT?"));
        Assert.Equal("0,+0.000000000000", Ask(simulator, "DLAY?2"));

        Send(simulator, "*RCL 3");
        Assert.Equal("+500.000000", Ask(simulator, "TRAT?"));
        Assert.Equal("0,+0.000001000000", Ask(simulator, "DLAY?2"));

        // Changing the recalled setup must not change what is stored in location 3.
        Send(simulator, "TRAT 700");
        Send(simulator, "DLAY 2,0,5e-6");
        Send(simulator, "*RCL 3");
        Assert.Equal("+500.000000", Ask(simulator, "TRAT?"));
        Assert.Equal("0,+0.000001000000", Ask(simulator, "DLAY?2"));

        Send(simulator, "*RCL 0");
        Assert.Equal("+10000.000000", Ask(simulator, "TRAT?"));
    }

    [Fact]
    public void LoweringAPrescaleFactorResetsAPhaseThatNoLongerFits()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "PRES 1,4");
        Send(simulator, "PHAS 1,3");
        Send(simulator, "PRES 2,4");
        Send(simulator, "PHAS 2,1");

        Send(simulator, "PRES 1,2");
        Send(simulator, "PRES 2,2");

        Assert.Equal("2", Ask(simulator, "PRES?1"));
        Assert.Equal("0", Ask(simulator, "PHAS?1"));
        Assert.Equal("1", Ask(simulator, "PHAS?2"));

        Send(simulator, "PRES 0,5");
        Assert.Equal("5", Ask(simulator, "PRES?0"));
    }

    [Fact]
    public void AmplitudeAndOffsetTogetherMustStayWithinTheOutputStage()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "LOFF 1,2");
        Send(simulator, "LAMP 1,4.5", 10); // 2 V + 4.5 V is more than 6 V
        Assert.Equal("+2.50", Ask(simulator, "LAMP?1"));

        Send(simulator, "LOFF 1,-1.5");
        Assert.Equal("-1.50", Ask(simulator, "LOFF?1"));
        Send(simulator, "LAMP 1,4.5");
        Assert.Equal("+4.50", Ask(simulator, "LAMP?1"));

        Send(simulator, "LOFF 1,-2", 10);
        Assert.Equal("-1.50", Ask(simulator, "LOFF?1"));
    }

    [Fact]
    public void LevelsAreKeptTo10Millivolts()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "LAMP 2,1.234");

        Assert.Equal("+1.23", Ask(simulator, "LAMP?2"));
    }

    [Fact]
    public void StepButtonsStopAtTheLimits()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "LAMP 1,5");

        Send(simulator, "SPLA 1,1", 10);
        Assert.Equal("+5.00", Ask(simulator, "LAMP?1"));

        Send(simulator, "SPLA 1,0");
        Assert.Equal("+4.90", Ask(simulator, "LAMP?1"));

        Send(simulator, "SSLO 1,0.5");
        Send(simulator, "SPLO 1,1");
        Assert.Equal("+0.50", Ask(simulator, "LOFF?1"));
        Send(simulator, "SPLO 1,1"); // 1.0 V + 4.9 V is still within 6 V
        Send(simulator, "SPLO 1,1", 10); // 1.5 V + 4.9 V is not
        Assert.Equal("+1.00", Ask(simulator, "LOFF?1"));
    }

    [Fact]
    public void StepSizesAreStoredPerChannelAndOutput()
    {
        var simulator = new Dg645Simulator();
        Send(simulator, "SSDL 3,1e-6");
        Send(simulator, "SSLA 2,0.25");

        Assert.Equal("+0.000001000000", Ask(simulator, "SSDL?3"));
        Assert.Equal("+0.000000001000", Ask(simulator, "SSDL?2"));
        Assert.Equal("+0.25", Ask(simulator, "SSLA?2"));
        Assert.Equal("+0.10", Ask(simulator, "SSLA?1"));

        Send(simulator, "SPDL 3,1");
        Assert.Equal("0,+0.000001001000", Ask(simulator, "DLAY?3"));
    }

    [Fact]
    public void InterfaceSettingsAreValidatedAndNormalised()
    {
        var simulator = new Dg645Simulator();

        Send(simulator, "IFCF 1,19200");
        Send(simulator, "IFCF 3, 07");
        Send(simulator, "IFCF 11,192.168.1.20");
        Send(simulator, "IFCF 4,0");

        Assert.Equal("19200", Ask(simulator, "IFCF?1"));
        Assert.Equal("7", Ask(simulator, "IFCF?3"));
        Assert.Equal("192.168.1.20", Ask(simulator, "IFCF?11"));
        Assert.Equal("0", Ask(simulator, "IFCF?4"));
        Assert.Equal("0.0.0.0", Ask(simulator, "IFCF?12"));
    }

    [Fact]
    public void TheDisplayAndPowerOnClearRoundTrip()
    {
        var simulator = new Dg645Simulator();

        Send(simulator, "DISP 12,1");
        Send(simulator, "*PSC 0");

        Assert.Equal("12,1", Ask(simulator, "DISP?"));
        Assert.Equal("0", Ask(simulator, "*PSC?"));
        Send(simulator, "DISP 12", 116);
    }

    [Fact]
    public void TheLockIsGrantedToOneInterfaceAtATime()
    {
        var simulator = new Dg645Simulator();

        Assert.Equal("1", Ask(simulator, "LOCK?"));
        Assert.Equal("0", Ask(simulator, "LOCK?"));
        Assert.Equal("1", Ask(simulator, "UNLK?"));
        Assert.Equal("0", Ask(simulator, "UNLK?"));
        Assert.Equal("1", Ask(simulator, "LOCK?"));
    }

    [Fact]
    public void AHungInstrumentSaysNothingButEveryLineIsStillRecorded()
    {
        var simulator = new Dg645Simulator { IsResponding = false };

        Assert.Empty(simulator.Process("*IDN?"));
        Assert.Empty(simulator.Process("FOO"));
        Assert.Equal(["*IDN?", "FOO"], simulator.GetReceivedLines());

        simulator.IsResponding = true;
        Assert.Equal(0, NextError(simulator)); // what it ignored left no errors
    }

    [Fact]
    public void CommandsMissingFromOlderFirmwareAreUndefined()
    {
        var simulator = new Dg645Simulator();
        simulator.UnsupportedCommands.Add("timb");
        simulator.UnsupportedCommands.Add("PRES");

        Assert.Empty(simulator.Process("TIMB?"));
        Assert.Equal(111, NextError(simulator));
        Send(simulator, "PRES 1,2", 111);
        Assert.Equal("0", Ask(simulator, "TSRC?"));
    }

    [Fact]
    public void TheTimebaseIsReported()
    {
        var simulator = new Dg645Simulator { Timebase = Timebase.Rubidium };

        Assert.Equal("2", Ask(simulator, "TIMB?"));
    }
}
