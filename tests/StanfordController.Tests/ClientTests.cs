using StanfordController.Core;
using StanfordController.Core.Protocol;
using StanfordController.Core.Simulation;
using StanfordController.Core.Transport;

namespace StanfordController.Tests;

/// <summary>A transport that answers from a script, for replies the simulator would never give.</summary>
internal sealed class ScriptedTransport(Func<string, IEnumerable<string>> respond) : IDg645Transport
{
    public const string Identity = "Stanford Research Systems,DG645,s/n001234,ver1.14.10E";

    private readonly Queue<string> _replies = new();

    public List<string> Written { get; } = [];

    public string Description => "Scripted DG645";

    public bool IsConnected { get; private set; }

    /// <summary>Answers *IDN? and LERR? like a healthy instrument, and everything else from <paramref name="answer"/>.</summary>
    public static ScriptedTransport Answering(Func<string, IEnumerable<string>> answer) => new(line => line switch
    {
        "*IDN?" => [Identity],
        "LERR?" => ["0"],
        _ => answer(line),
    });

    public Task ConnectAsync(CancellationToken cancellationToken)
    {
        IsConnected = true;
        return Task.CompletedTask;
    }

    public Task WriteLineAsync(string line, CancellationToken cancellationToken)
    {
        Written.Add(line);
        foreach (var reply in respond(line))
        {
            _replies.Enqueue(reply);
        }

        return Task.CompletedTask;
    }

    public Task<string> ReadLineAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        _replies.TryDequeue(out var line)
            ? Task.FromResult(line)
            : Task.FromException<string>(new TimeoutException("No response from the instrument."));

    public Task<string> DrainAsync(TimeSpan quietPeriod, CancellationToken cancellationToken)
    {
        var discarded = string.Join("\n", _replies);
        _replies.Clear();
        return Task.FromResult(discarded);
    }

    public ValueTask DisposeAsync()
    {
        IsConnected = false;
        return ValueTask.CompletedTask;
    }
}

/// <summary>The typed client on its own: argument checks, logging, audit hooks, raw commands and whole setups.</summary>
public class ClientTests
{
    private static async Task<(Dg645Client Client, Dg645Simulator Simulator)> ConnectAsync(Dg645Simulator? simulator = null)
    {
        simulator ??= new Dg645Simulator();
        var client = new Dg645Client(new SimulatorTransport(simulator)) { QueryTimeout = TimeSpan.FromMilliseconds(200) };
        await client.ConnectAsync();
        return (client, simulator);
    }

    [Fact]
    public async Task NothingIsSentBeforeConnecting()
    {
        var client = new Dg645Client(new SimulatorTransport());

        Assert.False(client.IsConnected);
        Assert.Null(client.Identity);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetTriggerSourceAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.SetBurstCountAsync(5));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ExecuteRawAsync("*IDN?", checkErrors: true));
    }

    [Fact]
    public async Task MemoryLocationsAndPrescalerIndexesAreCheckedBeforeSending()
    {
        var (client, simulator) = await ConnectAsync();
        var sent = simulator.GetReceivedLines().Count;

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.SaveSettingsAsync(0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.SaveSettingsAsync(10));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.RecallSettingsAsync(-1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.RecallSettingsAsync(10));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.GetPrescalePhaseAsync(PrescaleInput.Trigger));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.SetPrescalePhaseAsync(PrescaleInput.Trigger, 0));

        Assert.Equal(sent, simulator.GetReceivedLines().Count);
    }

    [Fact]
    public async Task ConnectingReadsTheIdentityAndClearsOldErrors()
    {
        var simulator = new Dg645Simulator();
        simulator.Process("FOO");
        simulator.Process("TSRC 9");
        var client = new Dg645Client(new SimulatorTransport(simulator)) { QueryTimeout = TimeSpan.FromMilliseconds(200) };
        var log = new List<CommunicationEventArgs>();
        client.Communication += (_, e) => log.Add(e);

        var identity = await client.ConnectAsync();

        Assert.Equal(simulator.Identity, identity);
        Assert.Equal(simulator.Identity, client.Identity);
        Assert.Equal("Simulated DG645", client.Description);
        Assert.Equal(["0"], simulator.Process("LERR?"));
        Assert.Contains(log, e => e.Direction == CommunicationDirection.Info && e.Text.Contains("Cleared 2 earlier error(s)"));
        Assert.Contains(log, e => e is { Direction: CommunicationDirection.Sent, Text: "*IDN?" });
        Assert.Contains(log, e => e.Direction == CommunicationDirection.Received && e.Text == simulator.Identity);
    }

    [Fact]
    public async Task BackgroundTrafficCanBeKeptOutOfTheLogButErrorsStillShow()
    {
        var (client, simulator) = await ConnectAsync();
        var log = new List<CommunicationEventArgs>();
        client.Communication += (_, e) =>
        {
            lock (log)
            {
                log.Add(e);
            }
        };

        using (client.SuppressTrafficLogging())
        {
            await client.GetTriggerSourceAsync();
            await Assert.ThrowsAsync<Dg645Exception>(() => client.SetTriggerSourceAsync((TriggerSource)9));
        }

        Assert.DoesNotContain(log, e => e.Direction is CommunicationDirection.Sent or CommunicationDirection.Received);
        Assert.Contains(log, e => e.Direction == CommunicationDirection.Error && e.Text.Contains("Illegal value"));

        await client.GetTriggerSourceAsync();
        Assert.Contains(log, e => e is { Direction: CommunicationDirection.Sent, Text: "TSRC?" });
    }

    [Fact]
    public async Task ChangesNotRecordedByTheirSenderAreReported()
    {
        var (client, _) = await ConnectAsync();
        var unrecorded = new List<string>();
        client.UnrecordedCommandSent += (_, command) =>
        {
            lock (unrecorded)
            {
                unrecorded.Add(command);
            }
        };

        await client.GetTriggerRateAsync();
        await client.SetTriggerSourceAsync(TriggerSource.SingleShot);
        using (client.BeginAuditedChange())
        {
            await client.SetTriggerRateAsync(500);
        }

        await client.ExecuteRawAsync("TSRC?;BURC 3", checkErrors: true);

        Assert.Equal(["TSRC 5", "TSRC?;BURC 3"], unrecorded);
    }

    [Fact]
    public async Task FirmwareGapsCanBeGivenInAdvance()
    {
        var (client, simulator) = await ConnectAsync();

        client.AssumeUnsupported(["PRES?1", "phas", "  timb?"]);

        Assert.Equal(["PHAS", "PRES", "TIMB"], client.UnsupportedCommands);
        Assert.False(client.Supports("PRES 1,2"));
        Assert.False(client.Supports("TIMB?"));
        Assert.True(client.Supports("TSRC?"));
        var error = await Assert.ThrowsAsync<Dg645UnsupportedCommandException>(() => client.GetTimebaseAsync());
        Assert.Equal("TIMB", error.Mnemonic);
        Assert.DoesNotContain("TIMB?", simulator.GetReceivedLines());
    }

    [Fact]
    public async Task TypedCommandsCollectEveryReplyAndError()
    {
        var (client, _) = await ConnectAsync();

        var queries = await client.ExecuteRawAsync("TSRC?;*IDN?", checkErrors: true);
        Assert.Equal(["0", client.Identity!], queries.Responses);
        Assert.Empty(queries.Errors);
        Assert.False(queries.TimedOut);

        var rejected = await client.ExecuteRawAsync("TSRC 9", checkErrors: true);
        Assert.Empty(rejected.Responses);
        Assert.Equal([10], rejected.Errors);

        var notChecked = await client.ExecuteRawAsync("TSRC 9", checkErrors: false);
        Assert.Empty(notChecked.Errors);

        // A query with no reply reads the error queue even when errors were not asked for, to say why.
        var unknown = await client.ExecuteRawAsync("FOO?", checkErrors: false);
        Assert.True(unknown.TimedOut);
        Assert.Contains(111, unknown.Errors);
    }

    [Fact]
    public async Task MalformedRepliesAreReported()
    {
        var transport = ScriptedTransport.Answering(line => line switch
        {
            "DISP?" => ["12"],
            "DLAY?2" => ["0,1e-6,7"],
            "TSRC?" => ["abc"],
            _ => [],
        });
        var client = new Dg645Client(transport) { QueryTimeout = TimeSpan.FromMilliseconds(100) };
        Assert.Equal(ScriptedTransport.Identity, await client.ConnectAsync());

        await Assert.ThrowsAsync<FormatException>(() => client.GetDisplayAsync());
        await Assert.ThrowsAsync<FormatException>(() => client.GetDelayAsync(Dg645Channel.A));
        await Assert.ThrowsAsync<FormatException>(() => client.GetTriggerSourceAsync());
    }

    [Fact]
    public async Task AQueryWithNoReplySaysWhetherTheInstrumentIsStillAnswering()
    {
        var transport = ScriptedTransport.Answering(_ => []);
        var client = new Dg645Client(transport) { QueryTimeout = TimeSpan.FromMilliseconds(100) };
        await client.ConnectAsync();

        var error = await Assert.ThrowsAsync<TimeoutException>(() => client.GetTriggerRateAsync());

        Assert.Contains("although the instrument is answering", error.Message);
        Assert.Equal("LERR?", transport.Written[^1]);
    }

    [Fact]
    public async Task DisconnectingReturnsTheFrontPanelUnlessAskedNotTo()
    {
        var (client, simulator) = await ConnectAsync();
        await client.DisconnectAsync();
        Assert.Equal("LCAL", simulator.GetReceivedLines()[^1]);
        Assert.False(client.IsConnected);

        var (other, otherSimulator) = await ConnectAsync();
        await other.DisconnectAsync(returnToLocal: false);
        Assert.DoesNotContain("LCAL", otherSimulator.GetReceivedLines());
    }

    [Fact]
    public async Task EveryTypedSettingRoundTrips()
    {
        var (client, _) = await ConnectAsync();

        await client.SetHoldoffAsync(1.5e-6);
        await client.SetInhibitAsync(InhibitMode.AB_CD);
        await client.SetAdvancedTriggeringAsync(true);
        await client.SetBurstDelayAsync(2e-6);
        await client.SetBurstPeriodAsync(5e-6);
        await client.SetBurstT0ModeAsync(BurstT0Mode.FirstDelayCycleOnly);
        await client.SetLinkAsync(Dg645Channel.D, Dg645Channel.C);
        await client.SetDelayStepAsync(Dg645Channel.D, 1e-6);
        await client.SetAmplitudeStepAsync(Dg645Output.CD, 0.5);
        await client.SetOffsetStepAsync(Dg645Output.CD, 0.25);
        await client.SetOffsetAsync(Dg645Output.EF, -0.5);
        await client.SetStandardEventEnableAsync(StandardEventFlags.CommandError);
        await client.SetServiceRequestEnableAsync(StatusByteFlags.EventStatusSummary);
        await client.SetInstrumentStatusEnableAsync(InstrumentStatusFlags.PllUnlock);
        await client.SetPowerOnStatusClearAsync(false);
        await client.SetInterfaceSettingAsync(InterfaceSetting.GpibAddress, " 12 ");

        Assert.Equal(1.5e-6, await client.GetHoldoffAsync(), 1e-15);
        Assert.Equal(InhibitMode.AB_CD, await client.GetInhibitAsync());
        Assert.True(await client.GetAdvancedTriggeringAsync());
        Assert.Equal(2e-6, await client.GetBurstDelayAsync(), 1e-15);
        Assert.Equal(5e-6, await client.GetBurstPeriodAsync(), 1e-15);
        Assert.Equal(BurstT0Mode.FirstDelayCycleOnly, await client.GetBurstT0ModeAsync());
        Assert.Equal(Dg645Channel.C, await client.GetLinkAsync(Dg645Channel.D));
        Assert.Equal(1e-6, await client.GetDelayStepAsync(Dg645Channel.D), 1e-15);
        Assert.Equal(0.5, await client.GetAmplitudeStepAsync(Dg645Output.CD), 1e-9);
        Assert.Equal(0.25, await client.GetOffsetStepAsync(Dg645Output.CD), 1e-9);
        Assert.Equal(-0.5, await client.GetOffsetAsync(Dg645Output.EF), 1e-9);
        Assert.Equal(StandardEventFlags.CommandError, await client.GetStandardEventEnableAsync());
        Assert.Equal(StatusByteFlags.EventStatusSummary, await client.GetServiceRequestEnableAsync());
        Assert.Equal(InstrumentStatusFlags.PllUnlock, await client.GetInstrumentStatusEnableAsync());
        Assert.False(await client.GetPowerOnStatusClearAsync());
        Assert.Equal("12", await client.GetInterfaceSettingAsync(InterfaceSetting.GpibAddress));
        Assert.Equal(0, await client.SelfTestAsync());
        Assert.Equal(0, await client.AutoCalibrateAsync());
        Assert.True(await client.OperationCompleteAsync());
        Assert.Equal(Timebase.Internal, await client.GetTimebaseAsync());
        Assert.True(await client.RequestLockAsync());
        Assert.True(await client.ReleaseLockAsync());
        Assert.Equal(0, await client.GetLastErrorAsync());
        Assert.Empty(await client.ReadErrorQueueAsync());
    }

    [Fact]
    public async Task ReadingAWholeSetupGetsEverySection()
    {
        var (client, _) = await ConnectAsync();

        var settings = await client.ReadSettingsAsync();

        Assert.Equal(client.Identity, settings.SourceIdentity);
        Assert.Equal(5, settings.Trigger.PrescaleFactors.Count);
        Assert.Equal(4, settings.Trigger.PrescalePhases.Count);
        Assert.Equal(Dg645Names.DelayChannels, settings.Delays.Select(d => d.Channel));
        Assert.Equal(Dg645Names.Outputs, settings.Outputs.Select(o => o.Output));
        Assert.Equal(1e-9, settings.Delays.Single(d => d.Channel == Dg645Channel.B).DelaySeconds, 1e-15);
    }

    [Fact]
    public async Task ASetupCanBeRestoredOverChannelsLinkedWithNegativeDelays()
    {
        var (client, _) = await ConnectAsync();
        var saved = await client.ReadSettingsAsync();

        // C is a pre-trigger 5 ns before A. Taking A back to T0 + 0 first would put C before T0.
        await client.SetDelayAsync(Dg645Channel.A, Dg645Channel.T0, 10e-9);
        await client.SetDelayAsync(Dg645Channel.C, Dg645Channel.A, -5e-9);
        await client.SetDelayAsync(Dg645Channel.E, Dg645Channel.C, -2e-9);

        await client.ApplySettingsAsync(saved);

        var restored = await client.ReadSettingsAsync();
        Assert.Empty(saved.Compare(restored));
    }

    [Fact]
    public async Task ASetupWithNegativeLinksCanBeApplied()
    {
        var (source, _) = await ConnectAsync();
        await source.SetDelayAsync(Dg645Channel.G, Dg645Channel.T0, 1e-6);
        await source.SetDelayAsync(Dg645Channel.A, Dg645Channel.G, -100e-9);
        await source.SetDelayAsync(Dg645Channel.B, Dg645Channel.A, -50e-9);
        var setup = await source.ReadSettingsAsync();

        var (target, _) = await ConnectAsync();
        await target.SetDelayAsync(Dg645Channel.B, Dg645Channel.T0, 3e-6);
        await target.SetDelayAsync(Dg645Channel.G, Dg645Channel.B, -1e-6);
        await target.ApplySettingsAsync(setup);

        Assert.Empty(setup.Compare(await target.ReadSettingsAsync()));
    }

    [Fact]
    public async Task ApplyingASetupReportsItsProgress()
    {
        var (client, _) = await ConnectAsync();
        var steps = new List<string>();

        await client.ApplySettingsAsync(new Dg645Settings(), new SynchronousProgress(steps.Add));

        Assert.Equal(["Trigger", "Burst", "Outputs", "Delays"], steps);
    }

    [Fact]
    public async Task ApplyingStopsAtTheFirstRejectedSetting()
    {
        var (client, _) = await ConnectAsync();
        var setup = new Dg645Settings();
        setup.Trigger.RateHz = 50e6; // above the 10 MHz limit
        setup.Burst.Count = 99;

        var error = await Assert.ThrowsAsync<Dg645Exception>(() => client.ApplySettingsAsync(setup));

        Assert.StartsWith("TRAT", error.Command);
        Assert.Equal(10, await client.GetBurstCountAsync()); // the burst section was never reached
    }

    [Fact]
    public void TimeFromT0FollowsReferencesAndStopsAtLoops()
    {
        var delays = new Dictionary<Dg645Channel, (Dg645Channel Reference, double Seconds)>
        {
            [Dg645Channel.A] = (Dg645Channel.T0, 1e-6),
            [Dg645Channel.B] = (Dg645Channel.A, -0.25e-6),
            [Dg645Channel.C] = (Dg645Channel.D, 1e-9),
            [Dg645Channel.D] = (Dg645Channel.C, 1e-9),
            [Dg645Channel.E] = (Dg645Channel.T1, 3e-9),
        };

        Assert.Equal(0.75e-6, Dg645Client.TimeFromT0(Dg645Channel.B, delays)!.Value, 1e-15);
        Assert.Equal(3e-9, Dg645Client.TimeFromT0(Dg645Channel.E, delays)!.Value, 1e-18);
        Assert.Equal(0.0, Dg645Client.TimeFromT0(Dg645Channel.T0, delays));
        Assert.Null(Dg645Client.TimeFromT0(Dg645Channel.C, delays));
        Assert.Null(Dg645Client.TimeFromT0(Dg645Channel.F, delays)); // not known
    }

    [Fact]
    public void DelaysInALoopAreStillAllApplied()
    {
        var delays = new[]
        {
            new ChannelDelaySettings { Channel = Dg645Channel.A, Reference = Dg645Channel.B },
            new ChannelDelaySettings { Channel = Dg645Channel.B, Reference = Dg645Channel.A },
            new ChannelDelaySettings { Channel = Dg645Channel.C, Reference = Dg645Channel.T0 },
        };

        var ordered = Dg645Client.OrderByReference(delays).Select(d => d.Channel).ToList();

        Assert.Equal(3, ordered.Count);
        Assert.Equal([Dg645Channel.A, Dg645Channel.B, Dg645Channel.C], ordered.Order());
    }

    [Fact]
    public void ADelayReferencedToAChannelOutsideTheSetupGoesFirst()
    {
        var delays = new[]
        {
            new ChannelDelaySettings { Channel = Dg645Channel.D, Reference = Dg645Channel.C },
            new ChannelDelaySettings { Channel = Dg645Channel.C, Reference = Dg645Channel.H },
        };

        Assert.Equal([Dg645Channel.C, Dg645Channel.D], Dg645Client.OrderByReference(delays).Select(d => d.Channel));
    }

    /// <summary>Reports straight away, unlike <see cref="Progress{T}"/>, which posts to another thread.</summary>
    private sealed class SynchronousProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
