using StanfordController.Core.Audit;
using StanfordController.Core.Protocol;
using StanfordController.Core.Units;
using StanfordController.Presentation.Mvvm;
using StanfordController.Presentation.ViewModels;

namespace StanfordController.Tests;

/// <summary>The terminal, a delay channel, an output, burst and trigger pages, each on its own.</summary>
public class PageViewModelTests
{
    private static async Task SendAsync(TerminalViewModel terminal, string line)
    {
        terminal.Input = line;
        await terminal.SendAsync();
    }

    [Fact]
    public async Task TheTerminalRemembersCommandsWithoutRepeats()
    {
        var (context, _) = await FakeContext.ConnectAsync();
        var terminal = new TerminalViewModel(context);

        await SendAsync(terminal, "*IDN?");
        await SendAsync(terminal, "TSRC?");
        await SendAsync(terminal, "TSRC?");

        terminal.HistoryUpCommand.Execute(null);
        Assert.Equal("TSRC?", terminal.Input);
        terminal.HistoryUpCommand.Execute(null);
        Assert.Equal("*IDN?", terminal.Input);
        terminal.HistoryUpCommand.Execute(null);
        Assert.Equal("*IDN?", terminal.Input);
        terminal.HistoryDownCommand.Execute(null);
        Assert.Equal("TSRC?", terminal.Input);
        terminal.HistoryDownCommand.Execute(null);
        Assert.Equal(string.Empty, terminal.Input);
    }

    [Fact]
    public async Task TerminalRepliesAreShownAndQueriesAreNotAudited()
    {
        var (context, simulator) = await FakeContext.ConnectAsync();
        var terminal = new TerminalViewModel(context);
        Assert.Equal(TerminalLineKind.Info, terminal.Lines[0].Kind);

        await SendAsync(terminal, "TSRC?;*IDN?");

        Assert.Contains(new TerminalLine(TerminalLineKind.Command, "TSRC?;*IDN?"), terminal.Lines);
        Assert.Contains(new TerminalLine(TerminalLineKind.Response, "0"), terminal.Lines);
        Assert.Contains(new TerminalLine(TerminalLineKind.Response, simulator.Identity), terminal.Lines);
        Assert.Empty(context.Audits);
        Assert.Equal(0, context.ExternalChanges);
        Assert.Equal(string.Empty, terminal.Input);
    }

    [Fact]
    public async Task TerminalChangesAreAuditedAndTellTheOtherPages()
    {
        var (context, simulator) = await FakeContext.ConnectAsync();
        var terminal = new TerminalViewModel(context);

        await SendAsync(terminal, "TSRC 5");

        Assert.Equal(new TerminalLine(TerminalLineKind.Info, "OK"), terminal.Lines[^1]);
        Assert.Equal(1, context.ExternalChanges);
        Assert.Equal((AuditActions.Command, "Terminal", (string?)null, "TSRC 5", "No errors reported"), Assert.Single(context.Audits));
        Assert.Equal(["5"], simulator.Process("TSRC?"));

        terminal.CheckErrors = false;
        await SendAsync(terminal, "TSRC 0");
        Assert.Equal(new TerminalLine(TerminalLineKind.Info, "Sent"), terminal.Lines[^1]);
        Assert.Equal("Sent without checking for errors", context.Audits[^1].Details);
    }

    [Fact]
    public async Task TerminalErrorsAreShownAndRecorded()
    {
        var (context, _) = await FakeContext.ConnectAsync();
        var terminal = new TerminalViewModel(context);

        await SendAsync(terminal, "TSRC 9");
        Assert.Equal(new TerminalLine(TerminalLineKind.Error, "Error 10: Illegal value"), terminal.Lines[^1]);
        Assert.Equal("The instrument reported: Illegal value (error 10)", context.Audits[^1].Details);

        await SendAsync(terminal, "FOO?");
        Assert.Contains(new TerminalLine(TerminalLineKind.Error, "No reply within the timeout."), terminal.Lines);
        Assert.Equal(new TerminalLine(TerminalLineKind.Error, "Error 111: Undefined command"), terminal.Lines[^1]);
    }

    [Fact]
    public void TheTerminalNeedsSomethingToSend()
    {
        var terminal = new TerminalViewModel(new FakeContext(new StanfordController.Core.Dg645Client(new StanfordController.Core.Transport.SimulatorTransport())));

        Assert.False(terminal.SendCommand.CanExecute(null));
        Assert.Equal("Type a command to send first, for example *IDN?", ((IExplainUnavailable)terminal.SendCommand).UnavailableReason);

        terminal.Input = "*IDN?";
        Assert.True(terminal.SendCommand.CanExecute(null));
    }

    [Fact]
    public void TheCommandReferenceCanBeSearchedAndCopiedIn()
    {
        var terminal = new TerminalViewModel(new FakeContext(new StanfordController.Core.Dg645Client(new StanfordController.Core.Transport.SimulatorTransport())));
        Assert.Equal(CommandCatalog.All.Count, terminal.FilteredCommands.Count());

        terminal.Filter = "  burst ";
        var found = terminal.FilteredCommands.ToList();

        Assert.NotEmpty(found);
        Assert.True(found.Count < CommandCatalog.All.Count);
        Assert.All(found, c => Assert.True(
            $"{c.Syntax} {c.Description} {c.Category}".Contains("burst", StringComparison.OrdinalIgnoreCase)));

        terminal.InsertCommand.Execute(found[0]);
        Assert.Equal(found[0].Example, terminal.Input);
        terminal.InsertCommand.Execute(null);
        Assert.Equal(found[0].Example, terminal.Input);
    }

    [Theory]
    [InlineData(TerminalLineKind.Command, ">")]
    [InlineData(TerminalLineKind.Response, "<")]
    [InlineData(TerminalLineKind.Error, "!")]
    [InlineData(TerminalLineKind.Info, "#")]
    public void TerminalLinesAreMarked(TerminalLineKind kind, string prefix) => Assert.Equal(prefix, new TerminalLine(kind, "x").Prefix);

    [Theory]
    [InlineData(Dg645Channel.A, Dg645Output.AB, true, "Start of AB pulse", "AB start")]
    [InlineData(Dg645Channel.B, Dg645Output.AB, false, "End of AB pulse", "AB end")]
    [InlineData(Dg645Channel.E, Dg645Output.EF, true, "Start of EF pulse", "EF start")]
    [InlineData(Dg645Channel.H, Dg645Output.GH, false, "End of GH pulse", "GH end")]
    public void EachChannelKnowsItsOutputAndRole(Dg645Channel channel, Dg645Output output, bool starts, string role, string shortRole)
    {
        var vm = new ChannelDelayViewModel(new FakeContext(new StanfordController.Core.Dg645Client(new StanfordController.Core.Transport.SimulatorTransport())), channel);

        Assert.Equal(output, vm.Output);
        Assert.Equal(starts, vm.StartsPulse);
        Assert.Equal(role, vm.Role);
        Assert.Equal(shortRole, vm.RoleShort);
        Assert.Equal(8, vm.ReferenceOptions.Count); // T0 and the seven other channels
        Assert.DoesNotContain(vm.ReferenceOptions, o => o.Value == (int)channel);
        Assert.Equal((int)Dg645Channel.T0, vm.ReferenceOptions[0].Value);
    }

    [Fact]
    public async Task ADelayIsTypedWrittenRecordedAndCanBeUndone()
    {
        var (context, _) = await FakeContext.ConnectAsync();
        var c = new ChannelDelayViewModel(context, Dg645Channel.C);
        await c.RefreshAsync();
        Assert.Equal("T0 + 0 s", c.ReadingText);
        Assert.Equal("0 s", c.DelayText);

        c.DelayText = "1.5 us";
        Assert.True(c.IsDirty);
        await ((AsyncRelayCommand)c.CommitCommand).ExecuteAsync();

        Assert.Equal("T0 + 1.5 µs", c.ReadingText);
        Assert.False(c.IsDirty);
        Assert.Equal((AuditActions.Changed, "Delay C", "T0 + 0 s", "T0 + 1.5 µs", (string?)null), Assert.Single(context.Audits));

        var undo = Assert.Single(context.UndoSteps);
        Assert.True(await undo.Undo());
        Assert.Equal("T0 + 0 s", c.ReadingText);
    }

    [Fact]
    public async Task StepButtonsMoveTheDelayByTheStepSize()
    {
        var (context, _) = await FakeContext.ConnectAsync();
        var a = new ChannelDelayViewModel(context, Dg645Channel.A);
        await a.RefreshAsync();
        Assert.Equal("1 ns", a.StepSize.Text);

        await ((AsyncRelayCommand)a.StepUpCommand).ExecuteAsync();
        await ((AsyncRelayCommand)a.StepUpCommand).ExecuteAsync();
        await ((AsyncRelayCommand)a.StepDownCommand).ExecuteAsync();

        Assert.Equal("T0 + 1 ns", a.ReadingText);
        Assert.Equal(3, context.UndoSteps.Count);
    }

    [Fact]
    public async Task ABadDelayIsNotSentAndARejectedOneShowsWhy()
    {
        var (context, simulator) = await FakeContext.ConnectAsync();
        var c = new ChannelDelayViewModel(context, Dg645Channel.C);
        await c.RefreshAsync();

        c.DelayText = "soon";
        await ((AsyncRelayCommand)c.CommitCommand).ExecuteAsync();
        Assert.StartsWith("\"soon\" is not a time.", c.Error);
        Assert.DoesNotContain(simulator.GetReceivedLines(), l => l.StartsWith("DLAY 4,", StringComparison.Ordinal));

        c.RevertCommand.Execute(null);
        Assert.Null(c.Error);
        Assert.False(c.IsDirty);

        Assert.False(await c.WriteAsync(Dg645Channel.T1, 1e-6));
        Assert.Equal("Illegal link (error 13)", c.Error);
        Assert.Equal("T0 + 0 s", c.ReadingText);
        Assert.Empty(context.UndoSteps);
    }

    [Fact]
    public void ALabelIsTrimmedAndOnlyAChangeIsReported()
    {
        var c = new ChannelDelayViewModel(new FakeContext(new StanfordController.Core.Dg645Client(new StanfordController.Core.Transport.SimulatorTransport())), Dg645Channel.C);
        var committed = new List<(string Before, string After)>();
        c.LabelCommitted += (_, change) => committed.Add(change);

        c.LabelText = "  Q-switch ";
        c.CommitLabelCommand.Execute(null);
        c.CommitLabelCommand.Execute(null);

        Assert.Equal([(string.Empty, "Q-switch")], committed);
        Assert.Equal("Q-switch", c.ChannelLabel);
        Assert.True(c.HasLabel);
        Assert.Equal("Start of CD pulse: Q-switch", c.RoleAndLabel);

        c.LabelText = "Camera";
        c.RevertLabelCommand.Execute(null);
        Assert.Equal("Q-switch", c.LabelText);

        c.ApplyLabel(null);
        Assert.False(c.HasLabel);
        Assert.Equal("Start of CD pulse", c.RoleAndLabel);
        Assert.Single(committed);
    }

    [Fact]
    public void ADelayFromT0IsShownWhenKnown()
    {
        var c = new ChannelDelayViewModel(new FakeContext(new StanfordController.Core.Dg645Client(new StanfordController.Core.Transport.SimulatorTransport())), Dg645Channel.D);

        c.AbsoluteSeconds = 2e-6;
        Assert.Equal("T0 + 2 µs", c.AbsoluteText);

        c.AbsoluteSeconds = null;
        Assert.Equal("—", c.AbsoluteText);

        c.ApplyReading(Dg645Channel.D, 0);
        Assert.Equal("Referenced to D, which this view does not offer.", c.Error);
    }

    [Theory]
    [InlineData(Dg645Output.T0, "Marks the start of each delay cycle.")]
    [InlineData(Dg645Output.AB, "Pulses from channel A to channel B.")]
    [InlineData(Dg645Output.GH, "Pulses from channel G to channel H.")]
    public void EachOutputDescribesItsPulse(Dg645Output output, string expected) =>
        Assert.Equal(expected, new OutputViewModel(new FakeContext(new StanfordController.Core.Dg645Client(new StanfordController.Core.Transport.SimulatorTransport())), output).Description);

    [Fact]
    public async Task TheNimPresetGivesANegativePulseFromZeroAndCanBeUndone()
    {
        var (context, _) = await FakeContext.ConnectAsync();
        var ab = new OutputViewModel(context, Dg645Output.AB);
        Assert.Null(ab.IdleVolts);
        await ab.RefreshAsync();
        Assert.Equal(0, ab.IdleVolts);
        Assert.Equal(2.5, ab.ActiveVolts);
        Assert.True(ab.IsPositive);

        await ((AsyncRelayCommand)ab.NimCommand).ExecuteAsync();

        Assert.False(ab.IsPositive);
        Assert.Equal(0, ab.IdleVolts!.Value, 1e-9);
        Assert.Equal(-0.8, ab.ActiveVolts!.Value, 1e-9);
        Assert.Equal("AB levels (NIM preset)", Assert.Single(context.Audits).Setting);

        var undo = Assert.Single(context.UndoSteps);
        Assert.True(await undo.Undo());
        Assert.True(ab.IsPositive);
        Assert.Equal(2.5, ab.ActiveVolts!.Value, 1e-9);
    }

    [Fact]
    public async Task TheTtlPresetGivesAFourVoltPositivePulse()
    {
        var (context, _) = await FakeContext.ConnectAsync();
        var cd = new OutputViewModel(context, Dg645Output.CD);
        await cd.RefreshAsync();

        await ((AsyncRelayCommand)cd.TtlCommand).ExecuteAsync();

        Assert.Equal(OutputViewModel.TtlAmplitude, cd.Amplitude.Value, 1e-9);
        Assert.Equal(0, cd.Offset.Value, 1e-9);
        Assert.True(cd.IsPositive);
    }

    [Fact]
    public async Task AmplitudeStepsAreRecordedAndCanBeUndone()
    {
        var (context, _) = await FakeContext.ConnectAsync();
        var ef = new OutputViewModel(context, Dg645Output.EF);
        await ef.RefreshAsync();

        await ((AsyncRelayCommand)ef.AmplitudeUpCommand).ExecuteAsync();

        Assert.Equal("2.60 V", ef.Amplitude.ValueText);
        Assert.Equal(("EF amplitude", "2.50 V", "2.60 V"), (context.Audits[0].Setting, context.Audits[0].OldValue, context.Audits[0].NewValue));
        Assert.True(await Assert.Single(context.UndoSteps).Undo());
        Assert.Equal("2.50 V", ef.Amplitude.ValueText);

        await ((AsyncRelayCommand)ef.OffsetDownCommand).ExecuteAsync();
        Assert.Equal("-0.10 V", ef.Offset.ValueText);
    }

    [Fact]
    public async Task TheBurstSummaryDescribesTheTrainOfCycles()
    {
        var (context, _) = await FakeContext.ConnectAsync();
        var burst = new BurstViewModel(context);
        Assert.Equal(string.Empty, burst.Summary);

        await burst.RefreshAsync();
        Assert.Equal("Each trigger starts 10 delay cycles, 1 µs apart, beginning 0 s after the trigger. " +
                     "The last cycle starts 9 µs after the trigger.", burst.Summary);

        burst.Count.Text = "1";
        await burst.Count.CommitAsync();
        Assert.StartsWith("Each trigger starts 1 delay cycle, ", burst.Summary);
        Assert.EndsWith("The last cycle starts 0 s after the trigger.", burst.Summary);
    }

    [Theory]
    [InlineData(TriggerSource.Internal, false, false)]
    [InlineData(TriggerSource.ExternalRising, false, false)]
    [InlineData(TriggerSource.SingleShotExternalRising, true, true)]
    [InlineData(TriggerSource.SingleShotExternalFalling, true, true)]
    [InlineData(TriggerSource.SingleShot, true, false)]
    [InlineData(TriggerSource.Line, false, false)]
    public void TheTriggerPageKnowsWhenTheTriggerButtonApplies(TriggerSource source, bool singleShot, bool external)
    {
        var trigger = new TriggerViewModel(new FakeContext(new StanfordController.Core.Dg645Client(new StanfordController.Core.Transport.SimulatorTransport())));

        trigger.Source.SetValue((int)source);

        Assert.Equal(singleShot, trigger.IsSingleShot);
        Assert.Equal(external, trigger.IsExternalSingleShot);
    }

    [Fact]
    public void OnlyTheOutputPrescalersHaveAPhase()
    {
        var trigger = new TriggerViewModel(new FakeContext(new StanfordController.Core.Dg645Client(new StanfordController.Core.Transport.SimulatorTransport())));

        Assert.Equal(5, trigger.Prescalers.Count);
        Assert.Equal("Trigger input", trigger.TriggerPrescaler.Name);
        Assert.False(trigger.TriggerPrescaler.HasPhase);
        Assert.Equal(["Output AB", "Output CD", "Output EF", "Output GH"], trigger.OutputPrescalers.Select(p => p.Name));
        Assert.All(trigger.OutputPrescalers, p => Assert.True(p.HasPhase));
    }

    [Fact]
    public async Task ThePrescalersReadEveryFactorAndPhase()
    {
        var (context, simulator) = await FakeContext.ConnectAsync();
        simulator.Process("PRES 2,4;PHAS 2,3");
        var trigger = new TriggerViewModel(context);

        await trigger.RefreshAsync();

        var cd = trigger.OutputPrescalers.Single(p => p.Input == PrescaleInput.CD);
        Assert.Equal(4, cd.Factor.Value);
        Assert.Equal(3, cd.Phase!.Value);
        Assert.Equal("10 kHz", trigger.Rate.Text);
        Assert.Equal(EngineeringUnits.Format(1.0, Quantity.Voltage), trigger.Level.Text);
    }
}
