using StanfordController.Core;
using StanfordController.Core.Profiles;
using StanfordController.Core.Protocol;
using StanfordController.Core.Transport;

namespace StanfordController.Tests;

/// <summary>Setup snapshots and their comparison, saved instruments, and configuration files.</summary>
public sealed class SettingsAndProfilesTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "tempo-settings-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => TestFolders.Delete(_directory);

    /// <summary>A setup with every delay and output, as <see cref="Dg645Client.ReadSettingsAsync"/> gives.</summary>
    private static Dg645Settings Full()
    {
        var settings = new Dg645Settings();
        foreach (var channel in Dg645Names.DelayChannels)
        {
            settings.Delays.Add(new ChannelDelaySettings { Channel = channel, Reference = Dg645Channel.T0, DelaySeconds = 1e-9 * (int)channel });
        }

        foreach (var output in Dg645Names.Outputs)
        {
            settings.Outputs.Add(new OutputLevelSettings { Output = output });
        }

        return settings;
    }

    [Fact]
    public void ASetupSurvivesJsonWithEnumsWrittenAsNames()
    {
        var settings = Full();
        settings.Description = "Beamline timing";
        settings.Trigger.Source = TriggerSource.SingleShotExternalRising;
        settings.Trigger.PrescaleFactors[2] = 8;
        settings.Burst.T0Mode = BurstT0Mode.FirstDelayCycleOnly;
        settings.Outputs[1].Polarity = OutputPolarity.Negative;

        var json = settings.ToJson();
        var copy = Dg645Settings.FromJson(json);

        Assert.Contains("\"SingleShotExternalRising\"", json);
        Assert.Contains("\"FirstDelayCycleOnly\"", json);
        Assert.Empty(settings.Compare(copy));
        Assert.Equal("Beamline timing", copy.Description);
        Assert.Equal(settings.SavedUtc, copy.SavedUtc);
        Assert.Equal(8, copy.Trigger.PrescaleFactors[2]);
    }

    [Fact]
    public async Task ASetupFileRoundTrips()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "bench" + Dg645Settings.FileExtension);
        var settings = Full();
        settings.Trigger.RateHz = 1234.5;

        await settings.SaveAsync(path);
        var loaded = await Dg645Settings.LoadAsync(path);

        Assert.Equal(1234.5, loaded.Trigger.RateHz);
        Assert.Empty(settings.Compare(loaded));
    }

    [Theory]
    [InlineData("null")]
    public void AFileWithoutASetupIsRejected(string json) =>
        Assert.Throws<InvalidDataException>(() => Dg645Settings.FromJson(json));

    [Fact]
    public void MissingSectionsTakeTheirDefaults()
    {
        var settings = Dg645Settings.FromJson("{ \"Description\": \"hand written\" }");

        Assert.Equal(TriggerSource.Internal, settings.Trigger.Source);
        Assert.Equal(10_000.0, settings.Trigger.RateHz);
        Assert.Equal(10, settings.Burst.Count);
        Assert.Empty(settings.Delays);
    }

    [Fact]
    public void IdenticalSetupsHaveNoDifferences()
    {
        Assert.Empty(Full().Compare(Full()));
        Assert.Empty(Full().DescribeDifferences(Full()));
    }

    [Fact]
    public void DifferencesSmallerThanTheInstrumentsResolutionAreIgnored()
    {
        var a = Full();
        var b = Full();
        b.Delays[0].DelaySeconds += 0.2e-12;
        b.Trigger.RateHz += 0.2e-6;
        b.Trigger.LevelVolts += 0.004;
        b.Outputs[0].AmplitudeVolts += 0.004;
        b.Burst.PeriodSeconds += 0.3e-12;

        Assert.Empty(a.Compare(b));

        b.Outputs[0].AmplitudeVolts += 0.01;
        Assert.Equal(["T0 amplitude"], a.DescribeDifferences(b));
    }

    [Fact]
    public void EachDifferenceIsNamedWithBothValues()
    {
        var before = Full();
        var after = Full();
        after.Trigger.Source = TriggerSource.SingleShot;
        after.Trigger.AdvancedTriggering = true;
        after.Trigger.PrescalePhases[1] = 2;
        after.Burst.Enabled = true;
        after.Burst.Count = 3;
        after.Delays.Single(d => d.Channel == Dg645Channel.C).Reference = Dg645Channel.A;
        after.Delays.Single(d => d.Channel == Dg645Channel.C).DelaySeconds = 1.5e-6;
        after.Outputs.Single(o => o.Output == Dg645Output.AB).AmplitudeVolts = 4;
        after.Outputs.Single(o => o.Output == Dg645Output.GH).Polarity = OutputPolarity.Negative;

        var changes = before.Compare(after);

        Assert.Equal(
            ["Trigger source", "Advanced triggering", "CD prescale phase", "Burst mode", "Burst count", "Delay C", "AB amplitude", "GH polarity"],
            changes.Select(c => c.Setting));
        Assert.Equal(new SettingChange("Trigger source", "Internal", "Single shot"), changes[0]);
        Assert.Equal(new SettingChange("Advanced triggering", "Off", "On"), changes[1]);
        Assert.Equal(new SettingChange("Burst count", "10", "3"), changes[4]);
        Assert.Equal("A + 1.5 µs", changes[5].After);
        Assert.Equal(new SettingChange("AB amplitude", "2.50 V", "4.00 V"), changes[6]);
        Assert.Equal(new SettingChange("GH polarity", "Positive", "Negative"), changes[7]);
    }

    [Fact]
    public void ASectionMissingFromOneSetupIsADifference()
    {
        var before = Full();
        var after = Full();
        after.Outputs.RemoveAll(o => o.Output == Dg645Output.GH);
        after.Delays.RemoveAll(d => d.Channel == Dg645Channel.H);
        after.Trigger.PrescaleFactors.RemoveAt(4);

        var changes = before.Compare(after);

        Assert.Contains(new SettingChange("GH output", "Set", "—"), changes);
        Assert.Contains(changes, c => c.Setting == "Delay H" && c.After == "—");
        Assert.Contains(new SettingChange("GH prescale factor", "1", "—"), changes);
    }

    [Theory]
    [InlineData(Dg645Channel.A, -1.5e-6, "A − 1.5 µs")]
    [InlineData(Dg645Channel.T0, 0, "T0 + 0 s")]
    [InlineData(Dg645Channel.C, 250e-9, "C + 250 ns")]
    public void DelaysAreDescribedAsThePagesShowThem(Dg645Channel reference, double seconds, string expected) =>
        Assert.Equal(expected, Dg645Settings.DescribeDelay(reference, seconds));

    [Fact]
    public void AMissingDelayIsShownAsADash() => Assert.Equal("—", Dg645Settings.DescribeDelay(null));

    [Theory]
    [InlineData(5025, false, "192.168.1.20")]
    [InlineData(5024, false, "192.168.1.20:5024")]
    [InlineData(5025, true, "Simulated instrument")]
    public void TheAddressShowsAPortOnlyWhenItIsNotTheUsualOne(int port, bool simulator, string expected) =>
        Assert.Equal(expected, new InstrumentProfile { Host = "192.168.1.20", Port = port, IsSimulator = simulator }.Address);

    [Fact]
    public void ACopyHasItsOwnLabels()
    {
        var profile = new InstrumentProfile { Name = "Laser" };
        profile.SetLabel(Dg645Channel.A, "Q-switch");

        var copy = profile.Clone();
        copy.SetLabel(Dg645Channel.A, "Flash lamp");
        copy.Name = "Copy";

        Assert.Equal(profile.Id, copy.Id);
        Assert.Equal("Q-switch", profile.LabelOf(Dg645Channel.A));
        Assert.Equal("Flash lamp", copy.LabelOf(Dg645Channel.A));
        Assert.Equal("Laser", profile.Name);
    }

    [Fact]
    public void LabelsAreTrimmedAndABlankLabelRemovesIt()
    {
        var profile = new InstrumentProfile();

        Assert.Equal(string.Empty, profile.LabelOf(Dg645Channel.B));
        Assert.True(profile.SetLabel(Dg645Channel.B, "  Camera  "));
        Assert.Equal("Camera", profile.LabelOf(Dg645Channel.B));
        Assert.False(profile.SetLabel(Dg645Channel.B, "Camera "));
        Assert.True(profile.SetLabel(Dg645Channel.B, "   "));
        Assert.Empty(profile.ChannelLabels);
        Assert.False(profile.SetLabel(Dg645Channel.B, null));
    }

    [Fact]
    public void ValidationExplainsEachProblem()
    {
        var profile = new InstrumentProfile { Name = " ", Host = "", Port = 0, TimeoutMs = 100 };

        var problems = profile.Validate([]);

        Assert.Equal(
        [
            "Enter a friendly name.",
            "Enter the instrument's IP address or host name.",
            "The port must be between 1 and 65535 (the DG645 uses 5025).",
            "The timeout must be between 200 and 60000 ms.",
        ], problems);
    }

    [Fact]
    public void NamesMustDifferIgnoringCaseAndSpaces()
    {
        var existing = new InstrumentProfile { Name = "Laser Lab", Host = "10.0.0.1" };
        var profile = new InstrumentProfile { Name = " laser lab ", Host = "10.0.0.2" };

        Assert.Equal(["Another instrument is already called \"laser lab\"."], profile.Validate([existing]));

        // An instrument being edited does not clash with itself.
        Assert.Empty(existing.Validate([existing]));
    }

    [Theory]
    [InlineData(1, 200, true)]
    [InlineData(65535, 60000, true)]
    [InlineData(65536, 3000, false)]
    [InlineData(5025, 60001, false)]
    [InlineData(-1, 3000, false)]
    public void PortsAndTimeoutsMustBeInRange(int port, int timeout, bool valid)
    {
        var profile = new InstrumentProfile { Name = "Bench", Host = "dg645.lab.local", Port = port, TimeoutMs = timeout };

        Assert.Equal(valid, profile.Validate([]).Count == 0);
    }

    [Fact]
    public void TheSimulatorNeedsNoAddressButStillATimeout()
    {
        var profile = new InstrumentProfile { Name = "Demo", IsSimulator = true, Port = 0, TimeoutMs = 10 };

        Assert.Equal(["The timeout must be between 200 and 60000 ms."], profile.Validate([]));
    }

    [Fact]
    public async Task EachProfileMakesTheRightKindOfConnection()
    {
        var demo = new InstrumentProfile { IsSimulator = true, TimeoutMs = 100 };
        await using var simulated = demo.CreateClient();
        Assert.IsType<SimulatorTransport>(simulated.Transport);
        Assert.Equal(TimeSpan.FromMilliseconds(200), simulated.QueryTimeout); // never shorter than 200 ms

        var bench = new InstrumentProfile { Host = " 10.1.2.3 ", Port = 5024, TimeoutMs = 4000 };
        await using var networked = bench.CreateClient();
        var transport = Assert.IsType<TcpTransport>(networked.Transport);
        Assert.Equal("10.1.2.3:5024", transport.Description);
        Assert.Equal(TimeSpan.FromMilliseconds(4000), networked.QueryTimeout);
    }

    [Fact]
    public void AConfigurationFromANewerReleaseIsRefused()
    {
        var error = Assert.Throws<InvalidDataException>(() => ConfigurationStore.Deserialize("{ \"FormatVersion\": 99, \"Instruments\": [] }"));
        Assert.Contains("newer version of Tempo", error.Message);
    }

    [Fact]
    public void HandWrittenConfigurationsWithMissingPartsStillOpen()
    {
        Assert.Empty(ConfigurationStore.Deserialize("{ \"Instruments\": null }"));

        var profile = Assert.Single(ConfigurationStore.Deserialize("{ \"Instruments\": [ { \"Name\": \"Bench\", \"Host\": \"10.0.0.9\", \"ChannelLabels\": null } ] }"));
        Assert.Equal("Bench", profile.Name);
        Assert.NotNull(profile.ChannelLabels);
        Assert.Equal(TcpTransport.DefaultPort, profile.Port);
        Assert.Equal(SetupOnConnect.Ask, profile.SetupOnConnect);
    }

    [Fact]
    public void AFileThatIsNotAConfigurationIsRefused() =>
        Assert.Throws<InvalidDataException>(() => ConfigurationStore.Deserialize("null"));

    [Fact]
    public void ConfigurationsAreReadableJson()
    {
        var profile = new InstrumentProfile { Name = "Bench", Host = "10.0.0.9", SetupOnConnect = SetupOnConnect.Restore, StoredSetup = Full() };

        var json = ConfigurationStore.Serialize([profile]);

        Assert.Contains("\"SetupOnConnect\": \"Restore\"", json);
        Assert.Contains($"\"FormatVersion\": {TempoConfiguration.CurrentFormatVersion}", json);
        Assert.DoesNotContain("\"Address\"", json); // worked out, not stored
        var copy = Assert.Single(ConfigurationStore.Deserialize(json));
        Assert.Empty(profile.StoredSetup!.Compare(copy.StoredSetup!));
    }

    [Fact]
    public void SavingCreatesTheFolderAndLeavesNoTemporaryFile()
    {
        var path = Path.Combine(_directory, "nested", "Laser lab" + ConfigurationStore.FileExtension);
        var store = new ConfigurationStore(path);
        Assert.False(store.Exists);
        Assert.Empty(store.Load());

        store.Save([new InstrumentProfile { Name = "Bench", Host = "10.0.0.9" }]);
        store.Save([new InstrumentProfile { Name = "Bench 2", Host = "10.0.0.10" }]);

        Assert.True(store.Exists);
        Assert.Equal("Laser lab", store.Name);
        Assert.Equal("Bench 2", Assert.Single(store.Load()).Name);
        Assert.False(File.Exists(path + ".tmp"));
    }
}
