using StanfordController.Core;
using StanfordController.Core.Audit;
using StanfordController.Core.Protocol;
using StanfordController.Core.Simulation;
using StanfordController.Core.Transport;
using StanfordController.Core.Units;
using StanfordController.Presentation.Services;
using StanfordController.Presentation.ViewModels;

namespace StanfordController.Tests;

/// <summary>Stands in for an instrument session, recording what a page reports back to it.</summary>
internal sealed class FakeContext(Dg645Client client) : IInstrumentContext
{
    public Dg645Client Client { get; } = client;

    public IDialogService Dialogs { get; } = new FakeDialogs();

    public List<(string Context, Exception Error)> Errors { get; } = [];

    public List<(string Action, string? Setting, string? OldValue, string? NewValue, string? Details)> Audits { get; } = [];

    public List<UndoStep> UndoSteps { get; } = [];

    public List<string> DisconnectRequests { get; } = [];

    public int SettingsChanged { get; private set; }

    public int ExternalChanges { get; private set; }

    public static async Task<(FakeContext Context, Dg645Simulator Simulator)> ConnectAsync()
    {
        var simulator = new Dg645Simulator();
        var client = new Dg645Client(new SimulatorTransport(simulator)) { QueryTimeout = TimeSpan.FromMilliseconds(200) };
        await client.ConnectAsync();
        return (new FakeContext(client), simulator);
    }

    public void ReportError(string context, Exception exception) => Errors.Add((context, exception));

    public void NotifySettingsChanged() => SettingsChanged++;

    public void RequestDisconnect(string reason) => DisconnectRequests.Add(reason);

    public void NotifyExternalChange() => ExternalChanges++;

    public IDisposable BeginChange() => Client.BeginAuditedChange();

    public void Audit(string action, string? setting = null, string? oldValue = null, string? newValue = null, string? details = null) =>
        Audits.Add((action, setting, oldValue, newValue, details));

    public void RecordUndo(UndoStep step) => UndoSteps.Add(step);
}

/// <summary>The three kinds of setting on every page (text, choice and on/off) on their own.</summary>
public class ParameterTests
{
    private static int Count(Dg645Simulator simulator, string prefix) =>
        simulator.GetReceivedLines().Count(line => line.StartsWith(prefix, StringComparison.Ordinal));

    private static EditableParameterViewModel<double> Rate(FakeContext context) =>
        Param.Number(context, "Internal rate", Quantity.Frequency,
            ct => context.Client.GetTriggerRateAsync(ct), (v, ct) => context.Client.SetTriggerRateAsync(v, ct), min: 100e-6, max: 10e6);

    [Fact]
    public async Task AValueIsParsedWrittenReadBackRecordedAndCanBeUndone()
    {
        var (context, simulator) = await FakeContext.ConnectAsync();
        var rate = Rate(context);
        var changed = 0;
        rate.ValueChanged += (_, _) => changed++;

        await rate.RefreshAsync();
        Assert.Equal("10 kHz", rate.Text);
        Assert.False(rate.IsDirty);
        Assert.True(rate.HasValue);

        rate.Text = "2.5 kHz";
        Assert.True(rate.IsDirty);
        await rate.CommitAsync();

        Assert.Null(rate.Error);
        Assert.Equal(2500, rate.Value);
        Assert.Equal("2.5 kHz", rate.ValueText);
        Assert.False(rate.IsDirty);
        Assert.Contains("TRAT 2500", simulator.GetReceivedLines());
        Assert.Equal((AuditActions.Changed, "Internal rate", "10 kHz", "2.5 kHz", (string?)null), Assert.Single(context.Audits));
        Assert.Equal(1, context.SettingsChanged);
        Assert.True(changed >= 2);

        var undo = Assert.Single(context.UndoSteps);
        Assert.Equal(("Internal rate", "10 kHz", "2.5 kHz"), (undo.Setting, undo.Before, undo.After));
        Assert.True(await undo.Undo());
        Assert.Equal(10_000, rate.Value);
        Assert.True(await undo.Redo());
        Assert.Equal(2500, rate.Value);
    }

    [Fact]
    public async Task CommittingUnchangedTextSendsNothing()
    {
        var (context, simulator) = await FakeContext.ConnectAsync();
        var rate = Rate(context);
        await rate.RefreshAsync();

        rate.Text = " 10 kHz ";
        Assert.False(rate.IsDirty);
        await rate.CommitAsync();

        Assert.Equal(0, Count(simulator, "TRAT "));
        Assert.Empty(context.Audits);
    }

    [Fact]
    public async Task TextThatIsNotAValueIsNeverSent()
    {
        var (context, simulator) = await FakeContext.ConnectAsync();
        var rate = Rate(context);
        await rate.RefreshAsync();

        rate.Text = "fast";
        await rate.CommitAsync();

        Assert.StartsWith("\"fast\" is not a frequency.", rate.Error);
        Assert.True(rate.HasError);
        Assert.True(rate.IsDirty);
        Assert.Equal(0, Count(simulator, "TRAT "));
        Assert.Empty(context.Audits);
        Assert.Empty(context.UndoSteps);

        rate.Revert();
        Assert.Null(rate.Error);
        Assert.Equal("10 kHz", rate.Text);
        Assert.False(rate.IsDirty);
    }

    [Fact]
    public async Task AValueOutsideTheLimitsSaysWhatTheyAre()
    {
        var (context, simulator) = await FakeContext.ConnectAsync();
        var rate = Rate(context);
        await rate.RefreshAsync();

        rate.Text = "20 MHz";
        await rate.CommitAsync();

        Assert.Equal("Must be between 100 µHz and 10 MHz.", rate.Error);
        Assert.Equal(0, Count(simulator, "TRAT "));
    }

    [Fact]
    public async Task AValueTheInstrumentRejectsShowsItsErrorAndWhatItStillHolds()
    {
        var (context, _) = await FakeContext.ConnectAsync();
        var level = Param.Number(context, "Threshold", Quantity.Voltage,
            ct => context.Client.GetTriggerLevelAsync(ct), (v, ct) => context.Client.SetTriggerLevelAsync(v, ct));
        await level.RefreshAsync();

        level.Text = "5";
        await level.CommitAsync();

        Assert.Equal("Illegal value (error 10)", level.Error);
        Assert.Equal("1.00 V", level.Text);
        Assert.Equal("Threshold", Assert.Single(context.Errors).Context);
        Assert.Empty(context.Audits);
        Assert.Empty(context.UndoSteps);
        Assert.Equal(0, context.SettingsChanged);
    }

    [Fact]
    public async Task AReadOnlyValueCannotBeEdited()
    {
        var (context, _) = await FakeContext.ConnectAsync();
        var mac = new EditableParameterViewModel<string>(context, "MAC address",
            ct => context.Client.GetMacAddressAsync(ct), null, v => v, (string text, out string value, out string? error) =>
            {
                value = text;
                error = null;
                return true;
            });
        await mac.RefreshAsync();

        mac.Text = "changed";

        Assert.True(mac.IsReadOnly);
        Assert.False(mac.IsDirty);
        Assert.False(await mac.WriteValueAsync("x"));
        await mac.CommitAsync();
        Assert.Equal("00:19:b3:0a:06:45", mac.Value);
        Assert.Empty(context.Audits);
    }

    [Fact]
    public async Task ASettingTheFirmwareLacksIsGreyedOutAndForgetsItsValue()
    {
        var (context, simulator) = await FakeContext.ConnectAsync();
        var timebase = Param.Integer(context, "Timebase", async ct => (long)await context.Client.GetTimebaseAsync(ct), null,
            hint: "Which oscillator the instrument runs from (TIMB?).");
        await timebase.RefreshAsync();
        Assert.Equal(0, timebase.Value);
        Assert.Null(timebase.Placeholder);
        Assert.Equal("Which oscillator the instrument runs from (TIMB?).", timebase.ToolTipText);

        simulator.UnsupportedCommands.Add("TIMB");
        await timebase.RefreshAsync();

        Assert.True(timebase.IsUnsupported);
        Assert.False(timebase.HasValue);
        Assert.Equal(string.Empty, timebase.Text);
        Assert.Equal("Not available", timebase.Placeholder);
        Assert.Equal(ParameterViewModel.UnsupportedText, timebase.ToolTipText);
        Assert.Null(timebase.Error);
        Assert.Empty(context.Errors);
    }

    [Theory]
    [InlineData("12", 1L, 100L, true, 12L)]
    [InlineData("1e2", 1L, 100L, true, 100L)]
    [InlineData(" 7 ", null, null, true, 7L)]
    [InlineData("1.5", 1L, 100L, false, 0L)]
    [InlineData("0", 1L, 100L, false, 0L)]
    [InlineData("101", 1L, 100L, false, 101L)]
    [InlineData("abc", null, null, false, 0L)]
    [InlineData("1e30", null, null, false, 0L)]
    public void WholeNumbersAreCheckedAgainstTheirLimits(string text, long? min, long? max, bool valid, long expected)
    {
        var ok = Param.IntegerParser(min, max)(text, out var value, out var error);

        Assert.Equal(valid, ok);
        Assert.Equal(valid, error is null);
        if (valid || expected != 0)
        {
            Assert.Equal(expected, value);
        }
    }

    [Fact]
    public void AWholeNumberOutOfRangeNamesTheRange()
    {
        Param.IntegerParser(1, 100)("0", out _, out var error);
        Assert.Equal("Must be between 1 and 100.", error);

        Param.IntegerParser(null, null)("x", out _, out error);
        Assert.Equal("\"x\" is not a whole number.", error);
    }

    [Theory]
    [InlineData(Quantity.Time, "is not a time")]
    [InlineData(Quantity.Frequency, "is not a frequency")]
    [InlineData(Quantity.Voltage, "is not a voltage")]
    public void ParseErrorsGiveExamplesForTheQuantity(Quantity quantity, string expected)
    {
        Assert.False(Param.NumberParser(quantity, null, null)("x", out _, out var error));
        Assert.Contains(expected, error);
        Assert.Contains("Examples", error);
    }

    [Fact]
    public async Task AnIpAddressMustBeAFullIPv4Address()
    {
        var (context, simulator) = await FakeContext.ConnectAsync();
        var address = Param.IpAddress(context, "Static IP address",
            ct => context.Client.GetInterfaceSettingAsync(InterfaceSetting.StaticIpAddress, ct),
            (v, ct) => context.Client.SetInterfaceSettingAsync(InterfaceSetting.StaticIpAddress, v, ct));
        await address.RefreshAsync();
        Assert.Equal("0.0.0.0", address.Text);

        foreach (var bad in new[] { "10.0.1", "::1", "300.1.1.1", "lab-pc" })
        {
            address.Text = bad;
            await address.CommitAsync();
            Assert.Equal($"\"{bad}\" is not an IPv4 address (e.g. 192.168.1.20).", address.Error);
        }

        Assert.Equal(0, Count(simulator, "IFCF 11,"));

        address.Text = "192.168.1.20";
        await address.CommitAsync();
        Assert.Null(address.Error);
        Assert.Equal("192.168.1.20", address.ValueText);
    }

    private static ChoiceParameterViewModel Source(FakeContext context) =>
        new(context, "Trigger source",
            Enum.GetValues<TriggerSource>().Select(s => new ChoiceOption((int)s, Dg645Names.Describe(s))).ToList(),
            async ct => (int)await context.Client.GetTriggerSourceAsync(ct),
            (v, ct) => context.Client.SetTriggerSourceAsync((TriggerSource)v, ct));

    [Fact]
    public async Task AChoiceIsWrittenRecordedAndCanBeUndone()
    {
        var (context, _) = await FakeContext.ConnectAsync();
        var source = Source(context);
        await source.RefreshAsync();
        Assert.Equal(0, source.SelectedValue);
        Assert.Equal("Internal", source.Selected!.ToString());

        Assert.True(await source.WriteValueAsync((int)TriggerSource.SingleShot));

        Assert.Equal((int)TriggerSource.SingleShot, source.SelectedValue);
        Assert.Equal((AuditActions.Changed, "Trigger source", "Internal", "Single shot", (string?)null), Assert.Single(context.Audits));
        var undo = Assert.Single(context.UndoSteps);
        Assert.True(await undo.Undo());
        Assert.Equal(0, source.SelectedValue);
        Assert.Equal(TriggerSource.Internal, await context.Client.GetTriggerSourceAsync());
    }

    [Fact]
    public async Task AChoiceTheInstrumentRejectsShowsWhatItStillHolds()
    {
        var (context, _) = await FakeContext.ConnectAsync();
        var source = Source(context);
        await source.RefreshAsync();

        Assert.False(await source.WriteValueAsync(9));

        Assert.Equal("Illegal value (error 10)", source.Error);
        Assert.Equal(0, source.SelectedValue);
        Assert.Empty(context.Audits);
        Assert.Empty(context.UndoSteps);
    }

    [Fact]
    public async Task ChoosingTheSameOptionAgainDoesNothing()
    {
        var (context, simulator) = await FakeContext.ConnectAsync();
        var source = Source(context);
        await source.RefreshAsync();

        source.Selected = source.Options[0];
        source.Selected = null;
        await Task.Delay(50);

        Assert.Equal(0, Count(simulator, "TSRC "));
    }

    [Fact]
    public void AValueNotInTheListIsReported()
    {
        var source = new ChoiceParameterViewModel(new FakeContext(new Dg645Client(new SimulatorTransport())), "Mode",
            [new ChoiceOption(0, "Off"), new ChoiceOption(1, "On")], _ => Task.FromResult(0), (_, _) => Task.CompletedTask);

        source.SetValue(42);

        Assert.Null(source.Selected);
        Assert.Null(source.SelectedValue);
        Assert.Equal("The instrument reported an unexpected value (42).", source.Error);
    }

    [Fact]
    public async Task ASwitchIsWrittenAndItsUndoAsksTheSameQuestion()
    {
        var (context, simulator) = await FakeContext.ConnectAsync();
        var allow = true;
        var questions = new List<bool>();
        var advanced = new ToggleParameterViewModel(context, "Advanced triggering",
            ct => context.Client.GetAdvancedTriggeringAsync(ct), (v, ct) => context.Client.SetAdvancedTriggeringAsync(v, ct))
        {
            ConfirmChange = value =>
            {
                questions.Add(value);
                return Task.FromResult(allow);
            },
        };
        await advanced.RefreshAsync();
        Assert.False(advanced.IsChecked);

        Assert.True(await advanced.WriteValueAsync(true));
        Assert.True(advanced.IsChecked);
        Assert.Equal((AuditActions.Changed, "Advanced triggering", "Off", "On", (string?)null), Assert.Single(context.Audits));
        var undo = Assert.Single(context.UndoSteps);

        allow = false;
        Assert.False(await undo.Undo());
        Assert.Equal([false], questions);
        Assert.True(advanced.IsChecked);
        Assert.DoesNotContain("ADVT 0", simulator.GetReceivedLines());

        allow = true;
        Assert.True(await undo.Undo());
        Assert.False(advanced.IsChecked);
        Assert.Contains("ADVT 0", simulator.GetReceivedLines());
    }

    [Fact]
    public async Task DecliningTheQuestionPutsTheSwitchBack()
    {
        var (context, simulator) = await FakeContext.ConnectAsync();
        var burst = new ToggleParameterViewModel(context, "Burst mode",
            ct => context.Client.GetBurstModeAsync(ct), (v, ct) => context.Client.SetBurstModeAsync(v, ct))
        {
            ConfirmChange = _ => Task.FromResult(false),
        };
        await burst.RefreshAsync();

        burst.IsChecked = true;
        for (var i = 0; i < 100 && burst.IsChecked; i++)
        {
            await Task.Delay(10);
        }

        Assert.False(burst.IsChecked);
        Assert.Equal(0, Count(simulator, "BURM "));
    }

    [Fact]
    public void ErrorsAreDescribedInPlainWords()
    {
        Assert.Equal("Illegal delay (error 12)", ParameterViewModel.DescribeError(new Dg645Exception("DLAY 2,0,-1", 12)));
        Assert.Equal(ParameterViewModel.UnsupportedText, ParameterViewModel.DescribeError(new Dg645UnsupportedCommandException("PRES?1")));
        Assert.Equal("No reply from the instrument", ParameterViewModel.DescribeError(new TimeoutException("long text")));
        Assert.Equal("Disk full", ParameterViewModel.DescribeError(new IOException("Disk full")));
    }
}
