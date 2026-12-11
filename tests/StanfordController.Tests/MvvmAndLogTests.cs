using System.ComponentModel;
using StanfordController.Core;
using StanfordController.Core.Audit;
using StanfordController.Core.Profiles;
using StanfordController.Presentation.Mvvm;
using StanfordController.Presentation.Services;
using StanfordController.Presentation.ViewModels;

namespace StanfordController.Tests;

/// <summary>The commands and change notification every page is built on, the communication log and the audit log.</summary>
public sealed class MvvmAndLogTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "tempo-mvvm-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => TestFolders.Delete(_directory);

    private sealed class Person : ObservableObject
    {
        private string _name = string.Empty;

        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value);
        }
    }

    [Fact]
    public void APropertyChangeIsAnnouncedOnlyWhenTheValueChanges()
    {
        var person = new Person();
        var changes = new List<string?>();
        ((INotifyPropertyChanged)person).PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        person.Name = "Ada";
        person.Name = "Ada";
        person.Name = "Grace";

        Assert.Equal(["Name", "Name"], changes);
    }

    [Fact]
    public void ACommandRunsOnlyWhenAllowedAndSaysWhyNot()
    {
        var allowed = false;
        var runs = 0;
        var command = new RelayCommand(() => runs++, () => allowed, () => "Not connected");
        var raised = 0;
        command.CanExecuteChanged += (_, _) => raised++;

        command.Execute(null);
        Assert.Equal(0, runs);
        Assert.Equal("Not connected", command.UnavailableReason);

        allowed = true;
        command.RaiseCanExecuteChanged();
        command.Execute(null);
        Assert.Equal(1, runs);
        Assert.Null(command.UnavailableReason);
        Assert.Equal(1, raised);

        var always = new RelayCommand(() => runs++);
        Assert.True(always.CanExecute(null));
        Assert.Null(always.UnavailableReason);
    }

    [Fact]
    public void ACommandWithAParameterIgnoresOneOfTheWrongType()
    {
        var received = new List<string?>();
        var command = new RelayCommand<string>(received.Add, text => text != "no");

        command.Execute("yes");
        command.Execute("no");
        command.Execute(42);

        Assert.Equal(["yes", null], received);
        Assert.False(command.CanExecute("no"));
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public async Task AnAsyncCommandCannotStartAgainWhileRunning()
    {
        var gate = new TaskCompletionSource();
        var runs = 0;
        var command = new AsyncRelayCommand(async () =>
        {
            runs++;
            await gate.Task;
        });
        var raised = 0;
        command.CanExecuteChanged += (_, _) => raised++;

        var running = command.ExecuteAsync();
        Assert.True(command.IsRunning);
        Assert.False(command.CanExecute(null));
        Assert.Equal("Already in progress. Wait for it to finish.", command.UnavailableReason);

        await command.ExecuteAsync(); // ignored
        Assert.Equal(1, runs);

        gate.SetResult();
        await running;
        Assert.False(command.IsRunning);
        Assert.True(command.CanExecute(null));
        Assert.Null(command.UnavailableReason);
        Assert.Equal(2, raised);
    }

    [Fact]
    public async Task AnAsyncCommandHandsItsErrorsToTheHandler()
    {
        Exception? caught = null;
        var command = new AsyncRelayCommand(() => throw new InvalidOperationException("boom"), onError: ex => caught = ex);

        await command.ExecuteAsync();

        Assert.Equal("boom", Assert.IsType<InvalidOperationException>(caught).Message);
        Assert.False(command.IsRunning);
    }

    [Fact]
    public async Task WithoutAHandlerAnAsyncCommandsErrorReachesTheCaller()
    {
        var command = new AsyncRelayCommand(() => Task.FromException(new TimeoutException()));

        await Assert.ThrowsAsync<TimeoutException>(() => command.ExecuteAsync());

        Assert.False(command.IsRunning);
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public async Task AnAsyncCommandThatIsNotAllowedGivesItsReason()
    {
        var runs = 0;
        var command = new AsyncRelayCommand(() =>
        {
            runs++;
            return Task.CompletedTask;
        }, () => false, unavailableReason: () => "Choose an instrument first.");

        await command.ExecuteAsync();

        Assert.Equal(0, runs);
        Assert.Equal("Choose an instrument first.", command.UnavailableReason);
    }

    [Fact]
    public async Task AnAsyncCommandWithAParameterPassesItOn()
    {
        var gate = new TaskCompletionSource();
        var received = new List<int>();
        var command = new AsyncRelayCommand<int>(async value =>
        {
            received.Add(value);
            await gate.Task;
        }, value => value > 0, () => "Pick a positive number.");

        Assert.False(command.CanExecute(-1));
        Assert.Equal("Pick a positive number.", command.UnavailableReason);

        var running = command.ExecuteAsync(3);
        Assert.False(command.CanExecute(5));
        Assert.Equal("Already in progress. Wait for it to finish.", command.UnavailableReason);
        await command.ExecuteAsync(4); // ignored while running
        gate.SetResult();
        await running;

        await command.ExecuteAsync(-2); // not allowed
        Assert.Equal([3], received);
    }

    [Fact]
    public void TheLogKeepsEntriesInOrderAndShowsWhichWayEachWent()
    {
        var log = new LogViewModel();
        var added = new List<LogEntry>();
        log.EntryAdded += (_, e) => added.Add(e);

        log.Add(CommunicationDirection.Sent, "*IDN?");
        log.Add(CommunicationDirection.Received, "Stanford Research Systems,DG645");
        log.Add(CommunicationDirection.Error, "Instrument error 10");
        log.Add(CommunicationDirection.Info, "Connected");

        Assert.Equal(["→", "←", "✕", "•"], log.Entries.Select(e => e.Marker));
        Assert.True(log.Entries[0].IsSent);
        Assert.True(log.Entries[1].IsReceived);
        Assert.True(log.Entries[2].IsError);
        Assert.Equal(4, added.Count);
        Assert.Equal(12, log.Entries[0].TimeText.Length); // HH:mm:ss.fff

        var lines = log.ExportText().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, lines.Length);
        Assert.EndsWith("  →  *IDN?", lines[0]);
    }

    [Fact]
    public void HidingTrafficKeepsConnectionEventsAndErrors()
    {
        var log = new LogViewModel { ShowTraffic = false };

        log.Add(CommunicationDirection.Sent, "TSRC?");
        log.Add(CommunicationDirection.Received, "0");
        log.Add(CommunicationDirection.Info, "Connected");
        log.Add(CommunicationDirection.Error, "No reply");

        Assert.Equal(["Connected", "No reply"], log.Entries.Select(e => e.Text));
    }

    [Fact]
    public void TheLogKeepsOnlyTheMostRecentEntries()
    {
        var log = new LogViewModel();
        for (var i = 0; i < LogViewModel.MaxEntries + 5; i++)
        {
            log.Add(CommunicationDirection.Info, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        Assert.Equal(LogViewModel.MaxEntries, log.Entries.Count);
        Assert.Equal("5", log.Entries[0].Text);

        log.ClearCommand.Execute(null);
        Assert.Empty(log.Entries);

        log.HideCommand.Execute(null);
        Assert.False(log.IsPanelVisible);
    }

    [Fact]
    public async Task TheAuditLogFillsInWhoWhereAndWithWhat()
    {
        var audit = new AuditLog(Path.Combine(_directory, "Audit trail"), "Tempo 9.9.9");
        var bench = new InstrumentProfile
        {
            Name = "Bench",
            Host = "192.168.1.50",
            LastKnownIdentity = "Stanford Research Systems,DG645,s/n004321,ver1.14.10E",
        };
        var demo = new InstrumentProfile { Name = "Demo", IsSimulator = true };

        audit.Record(bench, null, AuditActions.Changed, "Delay A", "T0 + 0 s", "T0 + 1 ns", reason: "  calibration  ");
        audit.Record(demo, "s/n000000", AuditActions.Changed, "Trigger rate", reason: "   ");
        Assert.Equal(0, await audit.FlushAsync());

        var records = audit.Store.ReadMonth(Assert.Single(audit.Store.Months()));
        Assert.Equal(2, records.Count);
        var first = records.Single(r => r.Instrument == "Bench");
        Assert.Equal("s/n004321", first.Serial);
        Assert.Equal("192.168.1.50", first.Address);
        Assert.Equal("calibration", first.Reason);
        Assert.Equal("Tempo 9.9.9", first.Software);
        Assert.Equal(AuditLog.CurrentUser, first.User);
        Assert.Equal(AuditLog.CurrentComputer, first.Computer);
        Assert.True((DateTimeOffset.Now - first.Time).Duration() < TimeSpan.FromMinutes(5));

        var second = records.Single(r => r.Instrument == "Demo");
        Assert.Equal("Simulator", second.Address);
        Assert.Equal("s/n000000", second.Serial);
        Assert.Null(second.Reason);
        Assert.False(audit.HasProblem);
        Assert.Equal(0, await audit.FlushOnExitAsync());
    }

    [Fact]
    public void TheAuditLogCanMoveToAnotherFolderAndBack()
    {
        var audit = new AuditLog(Path.Combine(_directory, "Audit trail"), "Tempo 9.9.9");
        Assert.True(audit.UsesDefaultFolder);
        Assert.Null(audit.SigningKey);

        var shared = Path.Combine(_directory, "Shared");
        audit.SetFolder(shared);
        Assert.Equal(Path.GetFullPath(shared), audit.Folder);
        Assert.False(audit.UsesDefaultFolder);

        audit.SetFolder("  ");
        Assert.True(audit.UsesDefaultFolder);
        Assert.Equal(audit.DefaultFolder, audit.Store.Folder);
    }

    [Fact]
    public void AnAuditLogWithAKeySignsInEveryFolder()
    {
        using var key = AuditSigningKey.Create();
        var audit = new AuditLog(Path.Combine(_directory, "Audit trail"), "Tempo 9.9.9", key);

        audit.SetFolder(Path.Combine(_directory, "Shared"));

        Assert.Same(key, audit.SigningKey);
        Assert.Same(key, audit.Store.SigningKey);
    }

    [Theory]
    [InlineData("Stanford Research Systems,DG645,s/n001234,ver1.14.10E", "s/n001234")]
    [InlineData("Stanford Research Systems,DG645, s/n001234 ,ver1", "s/n001234")]
    [InlineData("Stanford Research Systems,DG645", null)]
    [InlineData("Stanford Research Systems,DG645,,ver1", null)]
    [InlineData(null, null)]
    public void TheSerialNumberComesFromTheIdentity(string? identity, string? serial) =>
        Assert.Equal(serial, AuditLog.SerialFromIdentity(identity));
}
