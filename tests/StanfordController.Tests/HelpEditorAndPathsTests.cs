using StanfordController.Core.Profiles;
using StanfordController.Presentation.Help;
using StanfordController.Presentation.Mvvm;
using StanfordController.Presentation.Services;
using StanfordController.Presentation.ViewModels;

namespace StanfordController.Tests;

/// <summary>More of the user guide's Markdown, the instrument editor dialog, and where files are kept.</summary>
public sealed class HelpEditorAndPathsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "tempo-help-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => TestFolders.Delete(_directory);

    [Fact]
    public void RepeatedHeadingsGetNumberedAnchors()
    {
        var headings = Markdown.Parse("# Setup\n\n## Setup\n\n## Setup ##\n").OfType<MdHeading>().ToList();

        Assert.Equal(["setup", "setup-1", "setup-2"], headings.Select(h => h.Anchor));
        Assert.Equal("Setup", headings[2].Text);
        Assert.Equal([1, 2, 2], headings.Select(h => h.Level));
    }

    [Fact]
    public void AnOrderedListKeepsItsStartingNumber()
    {
        var list = Assert.IsType<MdList>(Assert.Single(Markdown.Parse("3. three\n4. four\n")));

        Assert.True(list.Ordered);
        Assert.Equal(3, list.Start);
        Assert.Equal(2, list.Items.Count);
    }

    [Fact]
    public void TwoSpacesAtTheEndOfALineBreakIt()
    {
        var paragraph = Assert.IsType<MdParagraph>(Assert.Single(Markdown.Parse("line one  \nline two")));

        Assert.Contains(paragraph.Inlines, i => i is MdLineBreak);
        Assert.Equal("line one line two", Markdown.PlainText(paragraph.Inlines));
    }

    [Fact]
    public void EscapedCharactersAreShownAsTheyAre()
    {
        var inlines = Markdown.ParseInlines(@"\*not bold\* and \`not code\`");

        Assert.Equal("*not bold* and `not code`", Assert.IsType<MdText>(Assert.Single(inlines)).Text);
    }

    [Fact]
    public void AnAddressInAngleBracketsIsALink()
    {
        var link = Assert.IsType<MdLink>(Assert.Single(Markdown.ParseInlines("<https://www.thinksrs.com>")));

        Assert.Equal("https://www.thinksrs.com", link.Target);
        Assert.Equal("https://www.thinksrs.com", Markdown.PlainText(link.Children));
    }

    [Fact]
    public void PicturesRulesAndShortTableRowsAreUnderstood()
    {
        var blocks = Markdown.Parse("![Delays page](images/delays.png)\n\n***\n\n| Key | Action |\n| --- | --- |\n| F1 |\n");

        var image = Assert.IsType<MdImage>(blocks[0]);
        Assert.Equal(("Delays page", "images/delays.png"), (image.Alt, image.Source));
        Assert.IsType<MdRule>(blocks[1]);
        var table = Assert.IsType<MdTable>(blocks[2]);
        var row = Assert.Single(table.Rows);
        Assert.Equal(2, row.Count);
        Assert.Empty(row[1]);
        Assert.Contains("Key Action", Markdown.PlainText(blocks));
        Assert.Contains("Delays page", Markdown.PlainText(blocks));
    }

    private static ProfileEditorViewModel Editor(InstrumentProfile? profile = null, params InstrumentProfile[] others) =>
        new(profile ?? new InstrumentProfile { Name = "Bench", Host = "10.0.0.5" }, others, isNew: profile is null);

    [Fact]
    public void TheEditorTitleSaysWhetherItAddsOrEdits()
    {
        Assert.Equal("Add instrument", Editor().Title);
        Assert.Equal("Edit Laser", Editor(new InstrumentProfile { Name = "Laser", Host = "10.0.0.6" }).Title);
    }

    [Fact]
    public void ProblemsShowOnlyAfterTheFirstSaveThenFollowTheTyping()
    {
        var editor = Editor();

        editor.PortText = "abc";
        Assert.False(editor.HasVisibleProblems);

        Assert.False(editor.TrySave());
        Assert.True(editor.HasVisibleProblems);
        Assert.Contains("The port must be a whole number (the DG645 uses 5025).", editor.Problems);

        editor.PortText = "5025";
        Assert.Empty(editor.Problems);
        Assert.False(editor.HasVisibleProblems);
        Assert.True(editor.TrySave());
    }

    [Fact]
    public void SavingTrimsTheFieldsAndLeavesTheOriginalAlone()
    {
        var original = new InstrumentProfile { Name = "Laser", Host = "10.0.0.6", Notes = "old" };
        var editor = Editor(original);

        editor.Name = "  Laser lab  ";
        editor.Host = " 10.0.0.7 ";
        editor.TimeoutText = " 5000 ";
        editor.Location = "   ";
        editor.Notes = " Check the cable ";
        editor.ConnectOnStartup = true;
        editor.SetupOnConnectChoice = ProfileEditorViewModel.SetupOnConnectOptions[1];

        Assert.True(editor.TrySave());
        var result = editor.Result;
        Assert.Equal(original.Id, result.Id);
        Assert.Equal(("Laser lab", "10.0.0.7", 5000), (result.Name, result.Host, result.TimeoutMs));
        Assert.Null(result.Location);
        Assert.Equal("Check the cable", result.Notes);
        Assert.True(result.ConnectOnStartup);
        Assert.Equal(SetupOnConnect.Restore, result.SetupOnConnect);
        Assert.Equal(("Laser", "old"), (original.Name, original.Notes));
    }

    [Fact]
    public void ANameAlreadyInUseIsRefused()
    {
        var editor = Editor(null, new InstrumentProfile { Name = "Bench", Host = "10.0.0.9" });

        Assert.False(editor.TrySave());
        Assert.Contains("Another instrument is already called \"Bench\".", editor.ProblemsText);
    }

    [Fact]
    public void ClearingTheSetupChoiceFallsBackToAsking()
    {
        var editor = Editor();
        editor.SetupOnConnectChoice = null!;

        Assert.Same(ProfileEditorViewModel.SetupOnConnectOptions[0], editor.SetupOnConnectChoice);
        Assert.StartsWith("No setup saved yet.", editor.StoredSetupText);
    }

    [Fact]
    public async Task TestingABadAddressSaysWhatIsWrongWithoutConnecting()
    {
        var editor = Editor();
        editor.Host = "192.168.1.300";

        await ((AsyncRelayCommand)editor.TestConnectionCommand).ExecuteAsync();

        Assert.False(editor.TestSucceeded);
        Assert.Equal("\"192.168.1.300\" is not a valid IP address or host name.", editor.TestResult);

        editor.Host = "";
        Assert.False(editor.TestConnectionCommand.CanExecute(null));
    }

    [Fact]
    public async Task TestingAnAddressWhereNothingListensSaysSo()
    {
        var editor = Editor(new InstrumentProfile { Name = "Nowhere", Host = "127.0.0.1", Port = 1, TimeoutMs = 500 });

        await ((AsyncRelayCommand)editor.TestConnectionCommand).ExecuteAsync();

        Assert.False(editor.TestSucceeded);
        Assert.False(string.IsNullOrEmpty(editor.TestResult));
    }

    [Fact]
    public async Task TestingAnInstrumentThatAnswersShowsItsIdentity()
    {
        await using var server = new FakeInstrumentServer();
        var editor = Editor(new InstrumentProfile { Name = "Loopback", Host = "127.0.0.1", Port = server.Port });

        await ((AsyncRelayCommand)editor.TestConnectionCommand).ExecuteAsync();

        Assert.True(editor.TestSucceeded, editor.TestResult);
        Assert.Equal($"Connected: {server.Simulator.Identity}", editor.TestResult);
    }

    [Fact]
    public void DataFilesLiveInTheDataFolder()
    {
        var data = Path.Combine("lab", "Tempo");
        var paths = new AppPaths(data, IsPortable: false);

        Assert.Equal(Path.Combine(data, "settings.json"), paths.SettingsPath);
        Assert.Equal(Path.Combine(data, "Default.tempo"), paths.DefaultConfigurationPath);
        Assert.Equal(Path.Combine("lab", "Strobe"), paths.PreviousDataDirectory);
        Assert.Equal(Path.Combine("usb", "Strobe-data"), new AppPaths(Path.Combine("usb", "Tempo-data"), IsPortable: true).PreviousDataDirectory);
    }

    [Fact]
    public void ThePortableFolderIsCreatedBesideTheProgram()
    {
        var paths = AppPaths.ForPortable(_directory);

        Assert.NotNull(paths);
        Assert.True(paths.IsPortable);
        Assert.Equal(Path.Combine(_directory, AppPaths.PortableFolderName), paths.DataDirectory);
        Assert.True(Directory.Exists(paths.DataDirectory));
        Assert.Empty(Directory.EnumerateFileSystemEntries(paths.DataDirectory));
    }

    [Fact]
    public void PreferencesAreSavedIntoAFolderThatDoesNotExistYet()
    {
        var store = new AppSettingsStore(Path.Combine(_directory, "new", "settings.json"));

        store.Save(new AppSettings { Theme = AppTheme.Dark, RecentConfigurations = ["a.tempo", "b.tempo"], AuditFolder = "Shared" });

        var loaded = store.Load();
        Assert.Equal(AppTheme.Dark, loaded.Theme);
        Assert.Equal(["a.tempo", "b.tempo"], loaded.RecentConfigurations);
        Assert.Equal("Shared", loaded.AuditFolder);
        Assert.Contains("\"Dark\"", File.ReadAllText(store.FilePath));
        Assert.False(File.Exists(store.FilePath + ".tmp"));
    }
}
