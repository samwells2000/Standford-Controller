using System.Security.Cryptography;
using System.Text;
using StanfordController.Core.Audit;
using StanfordController.Core.Profiles;
using StanfordController.Presentation.Mvvm;
using StanfordController.Presentation.Services;
using StanfordController.Presentation.ViewModels;

namespace StanfordController.Tests;

/// <summary>Signed audit trail records: the key, the signatures, tampering of every kind, and the download.</summary>
public sealed class AuditSigningTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "tempo-signing-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => TestFolders.Delete(_directory);

    private string AuditFolder => Path.Combine(_directory, "Audit trail");

    private static AuditRecord Record(int second, string setting = "Delay A", string? newValue = "T0 + 1 µs") => new()
    {
        Time = new DateTimeOffset(2026, 11, 3, 9, 15, second, TimeSpan.Zero),
        User = @"LAB\jsmith",
        Computer = "LABPC1",
        Instrument = "Laser lab DG645",
        Serial = "s/n001234",
        Action = AuditActions.Changed,
        Setting = setting,
        OldValue = "T0 + 0 s",
        NewValue = newValue,
        Software = "Tempo 1.0.0",
    };

    /// <summary>Writes <paramref name="count"/> signed records and returns the file and the key.</summary>
    private (string Path, AuditSigningKey Key) WriteSigned(int count)
    {
        var key = AuditSigningKey.Create();
        var store = new AuditTrailStore(AuditFolder, key);
        for (var i = 0; i < count; i++)
        {
            store.Append(Record(i, newValue: $"T0 + {i} ns"));
        }

        return (store.FilePathFor(Record(0).Time, "LABPC1"), key);
    }

    private static List<string> Lines(string path)
    {
        File.SetAttributes(path, FileAttributes.Normal);
        return File.ReadAllLines(path).ToList();
    }

    private static void Rewrite(string path, IEnumerable<string> lines) => File.WriteAllLines(path, lines, new UTF8Encoding(true));

    /// <summary>The seal at the end of a line: the text after its last comma.</summary>
    private static string SealOf(string line) => line[(line.LastIndexOf(',') + 1)..];

    [Fact]
    public void AKeySignsAndOthersCanCheckWithThePublicKeyAlone()
    {
        using var key = AuditSigningKey.Create();

        var signature = key.Sign("record");

        Assert.Matches("^[0-9a-f]{128}$", signature);
        Assert.True(AuditSigningKey.Verify(key.PublicKey, "record", signature));
        Assert.False(AuditSigningKey.Verify(key.PublicKey, "record!", signature));
        Assert.False(AuditSigningKey.Verify(AuditSigningKey.Create().PublicKey, "record", signature));
        Assert.False(AuditSigningKey.Verify("not a key", "record", signature));
        Assert.False(AuditSigningKey.Verify(key.PublicKey, "record", "zz"));
        Assert.Matches("^[0-9A-F]{4} [0-9A-F]{4} [0-9A-F]{4} [0-9A-F]{4}$", key.Fingerprint);
        Assert.Equal(key.Fingerprint, AuditSigningKey.FingerprintOf(key.PublicKey));
    }

    [Fact]
    public void TheKeyIsKeptBetweenRunsAndOnlyItsOwnerCanReadIt()
    {
        var path = Path.Combine(_directory, AuditSigningKey.DefaultFileName);

        string publicKey;
        using (var first = AuditSigningKey.LoadOrCreate(path))
        {
            publicKey = first.PublicKey;
        }

        using var again = AuditSigningKey.LoadOrCreate(path);
        Assert.Equal(publicKey, again.PublicKey);
        Assert.False(File.Exists(path + ".tmp"));

        // Encrypted with the user's login on Windows; readable by its owner only elsewhere.
        var stored = File.ReadAllBytes(path);
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal((byte)'P', stored[0]);
        }
        else
        {
            Assert.Equal((byte)'R', stored[0]);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }
    }

    [Fact]
    public void AKeyFileThatCannotBeReadIsReplaced()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, AuditSigningKey.DefaultFileName);
        File.WriteAllBytes(path, [(byte)'R', 1, 2, 3]);

        using var key = AuditSigningKey.LoadOrCreate(path);

        Assert.True(AuditSigningKey.Verify(key.PublicKey, "x", key.Sign("x")));
        using var again = AuditSigningKey.LoadOrCreate(path);
        Assert.Equal(key.PublicKey, again.PublicKey);
    }

    [Fact]
    public void SignedRecordsVerifyAndSayWhichKeySignedThem()
    {
        var (path, key) = WriteSigned(3);

        var check = AuditTrailStore.Verify(path);

        Assert.True(check.IsIntact, check.Message);
        Assert.True(check.IsFullySigned);
        Assert.Equal(3, check.Records); // the key record is checked but not counted
        Assert.Equal([key.Fingerprint], check.SigningKeys);
        Assert.Contains(key.Fingerprint, check.Message);
        Assert.Contains("signed", check.Message);

        // Reading gives the changes only; the key record is plumbing for the check.
        var records = AuditTrailStore.ReadFile(path);
        Assert.Equal(3, records.Count);
        Assert.All(records, r => Assert.Matches("^[0-9a-f]{128}$", r.Hash!));
        Assert.Contains(Lines(path), l => l.Contains(AuditActions.SigningKey) && l.Contains(key.PublicKey));
    }

    [Fact]
    public void AnEditedValueIsFound()
    {
        var (path, _) = WriteSigned(3);
        var lines = Lines(path);

        Rewrite(path, lines.Select((l, i) => i == 3 ? l.Replace("T0 + 1 ns", "T0 + 9 ns") : l));

        var check = AuditTrailStore.Verify(path);
        Assert.False(check.IsIntact);
        Assert.Equal(4, check.FirstBadLine);
    }

    [Fact]
    public void RecomputingTheHashesAfterAnEditNoLongerHidesIt()
    {
        var (path, _) = WriteSigned(3);
        var lines = Lines(path);

        // What someone could do to the old hash-only files: edit a record, then recompute every SHA-256 after it.
        var previous = SealOf(lines[2]);
        for (var i = 3; i < lines.Count; i++)
        {
            var body = lines[i][..lines[i].LastIndexOf(',')];
            if (i == 3)
            {
                body = body.Replace("T0 + 1 ns", "T0 + 9 ns");
            }

            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(previous + "\n" + body)));
            lines[i] = body + "," + hash;
            previous = hash;
        }

        Rewrite(path, lines);

        var check = AuditTrailStore.Verify(path);
        Assert.False(check.IsIntact);
        Assert.Equal(4, check.FirstBadLine);
    }

    [Fact]
    public void ReSigningWithAnotherKeyShowsAsADifferentKey()
    {
        var (path, original) = WriteSigned(2);
        File.SetAttributes(path, FileAttributes.Normal);
        File.Delete(path);

        // Someone rewrites the whole month with a key of their own.
        var forger = AuditSigningKey.Create();
        var store = new AuditTrailStore(AuditFolder, forger);
        store.Append(Record(0, newValue: "T0 + 0 ns"));
        store.Append(Record(1, newValue: "T0 + 5 ns"));

        var check = AuditTrailStore.Verify(path);
        Assert.True(check.IsIntact);
        Assert.Equal([forger.Fingerprint], check.SigningKeys);
        Assert.DoesNotContain(original.Fingerprint, check.Message);
    }

    [Fact]
    public void RemovingOrInsertingARecordIsFound()
    {
        var (path, _) = WriteSigned(4);
        var lines = Lines(path);

        Rewrite(path, lines.Where((_, i) => i != 3));
        Assert.Equal(4, AuditTrailStore.Verify(path).FirstBadLine);

        var copied = lines.ToList();
        copied.Insert(3, lines[4]);
        Rewrite(path, copied);
        Assert.False(AuditTrailStore.Verify(path).IsIntact);
    }

    [Fact]
    public void RemovingTheKeyRecordBreaksTheChain()
    {
        var (path, _) = WriteSigned(2);
        var lines = Lines(path);

        Rewrite(path, lines.Where((_, i) => i != 1));

        var check = AuditTrailStore.Verify(path);
        Assert.False(check.IsIntact);
        Assert.Equal(2, check.FirstBadLine);
    }

    [Fact]
    public void AnUnsignedRecordAfterSignedOnesIsAChange()
    {
        var (path, _) = WriteSigned(2);

        // A record added by Tempo without a key, or by someone writing hashes by hand.
        new AuditTrailStore(AuditFolder).Append(Record(9));

        var check = AuditTrailStore.Verify(path);
        Assert.False(check.IsIntact);
        Assert.Equal(5, check.FirstBadLine); // header, key record, two signed records, then the unsigned one
    }

    [Fact]
    public void OlderUnsignedFilesStillVerifyButSaySo()
    {
        var store = new AuditTrailStore(AuditFolder);
        store.Append(Record(0));
        store.Append(Record(1));
        var path = store.FilePathFor(Record(0).Time, "LABPC1");

        var check = AuditTrailStore.Verify(path);

        Assert.True(check.IsIntact, check.Message);
        Assert.False(check.IsFullySigned);
        Assert.Equal(2, check.UnsignedRecords);
        Assert.Empty(check.SigningKeys!);
        Assert.Contains("before records were signed", check.Message);
    }

    [Fact]
    public void AMonthStartedBeforeSigningCarriesOnSigned()
    {
        var unsigned = new AuditTrailStore(AuditFolder);
        unsigned.Append(Record(0));
        unsigned.Append(Record(1));

        var key = AuditSigningKey.Create();
        var signed = new AuditTrailStore(AuditFolder, key);
        signed.Append(Record(2));
        signed.Append(Record(3));
        var path = signed.FilePathFor(Record(0).Time, "LABPC1");

        var check = AuditTrailStore.Verify(path);

        Assert.True(check.IsIntact, check.Message);
        Assert.Equal(4, check.Records); // two unsigned and two signed, after the key record
        Assert.Equal(2, check.UnsignedRecords);
        Assert.Equal([key.Fingerprint], check.SigningKeys);
        Assert.Equal(4, AuditTrailStore.ReadFile(path).Count);
        Assert.Single(Lines(path), l => l.Contains(AuditActions.SigningKey));
    }

    [Fact]
    public void ANewKeyIsAnnouncedOnceAndBothKeysAreReported()
    {
        var first = AuditSigningKey.Create();
        var second = AuditSigningKey.Create();
        new AuditTrailStore(AuditFolder, first).Append(Record(0));
        new AuditTrailStore(AuditFolder, second).Append(Record(1));
        var store = new AuditTrailStore(AuditFolder, second);
        store.Append(Record(2));
        var path = store.FilePathFor(Record(0).Time, "LABPC1");

        var check = AuditTrailStore.Verify(path);

        Assert.True(check.IsIntact, check.Message);
        Assert.Equal([first.Fingerprint, second.Fingerprint], check.SigningKeys);
        Assert.Equal(2, Lines(path).Count(l => l.Contains(AuditActions.SigningKey)));
    }

    [Fact]
    public void AFileCutShortAfterItsLastRecordKeepsItsChain()
    {
        var (path, key) = WriteSigned(2);
        var text = File.ReadAllText(path);
        File.SetAttributes(path, FileAttributes.Normal);
        File.WriteAllText(path, text.TrimEnd('\r', '\n'), new UTF8Encoding(true));

        new AuditTrailStore(AuditFolder, key).Append(Record(5));

        var check = AuditTrailStore.Verify(path);
        Assert.True(check.IsIntact, check.Message);
        Assert.Equal(3, AuditTrailStore.ReadFile(path).Count);
    }

    [Fact]
    public void TheDownloadIsTabSeparatedOldestFirstUnderItsNotes()
    {
        var newer = Record(5) with { Details = "two\nlines", Reason = "tab\there", Hash = "abc" };
        var older = Record(1, setting: "Trigger rate", newValue: null);

        var text = AuditExport.ToTabSeparated([newer, older], ["Tempo audit trail", "Integrity check: passed\nsecond line"]);
        var lines = text.Split("\r\n");

        Assert.Equal("# Tempo audit trail", lines[0]);
        Assert.Equal("# Integrity check: passed second line", lines[1]);
        Assert.Equal(string.Join("\t", AuditTrailStore.Columns), lines[2]);
        var first = lines[3].Split('\t');
        var second = lines[4].Split('\t');
        Assert.Equal(AuditTrailStore.Columns.Count, first.Length);
        Assert.Equal("Trigger rate", first[7]);
        Assert.Equal(string.Empty, first[9]);
        Assert.Equal("two lines", second[11]);
        Assert.Equal("tab here", second[10]);
        Assert.Equal("abc", second[13]);
        Assert.Equal("2026-11-03 09:15:01.000 +00:00", first[0]);
        Assert.Equal(string.Empty, lines[5]);
        Assert.Equal(6, lines.Length);
    }

    [Fact]
    public async Task TheAuditTrailWindowDownloadsWhatIsOnShowAndRecordsIt()
    {
        var key = AuditSigningKey.Create();
        var audit = new AuditLog(AuditFolder, "Tempo 1.0.0", key);
        var dialogs = new FakeDialogs();
        var bench = new InstrumentProfile { Name = "Bench", Host = "10.0.0.5" };
        var laser = new InstrumentProfile { Name = "Laser", Host = "10.0.0.6" };
        audit.Record(bench, "s/n000001", AuditActions.Changed, "Trigger rate", "10 kHz", "2 kHz");
        audit.Record(laser, "s/n000002", AuditActions.Changed, "Delay A", "T0 + 0 s", "T0 + 5 ns");
        audit.Record(bench, "s/n000001", AuditActions.Changed, "Burst count", "10", "3");
        Assert.Equal(0, await audit.FlushAsync());

        var window = new AuditTrailViewModel(audit, dialogs, _ => { });
        Assert.Equal($"Signing key {key.Fingerprint}", window.SigningKeyText);
        window.SelectedInstrument = "Bench";
        Assert.True(window.ExportCommand.CanExecute(null));

        // Cancelling the file picker saves nothing.
        await window.ExportAsync();

        dialogs.SaveFilePath = Path.Combine(_directory, "export.txt");
        await window.ExportAsync();

        var lines = File.ReadAllLines(dialogs.SaveFilePath);
        Assert.Contains(lines, l => l == "# Integrity check: passed");
        Assert.Contains(lines, l => l.StartsWith("# Month ", StringComparison.Ordinal) && l.Contains("instrument: Bench") && l.Contains("2 records"));
        Assert.Contains(lines, l => l.Contains(key.Fingerprint));
        var records = lines.SkipWhile(l => l.StartsWith('#')).Skip(1).ToList();
        Assert.Equal(2, records.Count);
        Assert.Contains("Trigger rate", records[0]); // oldest first
        Assert.Contains("Burst count", records[1]);
        Assert.DoesNotContain(records, r => r.Contains("Laser"));

        // The download is in the audit trail too.
        Assert.Equal(0, await audit.FlushAsync());
        var month = audit.Store.Months().Single();
        var exported = Assert.Single(audit.Store.ReadMonth(month), r => r.Action == AuditActions.Exported);
        Assert.Contains(dialogs.SaveFilePath, exported.Details);
        Assert.All(audit.Store.Files(), f => Assert.True(AuditTrailStore.Verify(f).IsFullySigned));

        // Nothing on show, nothing to download.
        window.SearchText = "no such record";
        Assert.False(window.ExportCommand.CanExecute(null));
        Assert.Equal("There are no records on show to download.", ((IExplainUnavailable)window.ExportCommand).UnavailableReason);
        window.Detach();
    }

    [Fact]
    public async Task TheIntegrityCheckNamesTheKeyAndPointsOutUnsignedFiles()
    {
        var key = AuditSigningKey.Create();
        var audit = new AuditLog(AuditFolder, "Tempo 1.0.0", key);
        audit.Record(new InstrumentProfile { Name = "Bench" }, null, AuditActions.Connected);
        Assert.Equal(0, await audit.FlushAsync());
        var window = new AuditTrailViewModel(audit, new FakeDialogs(), _ => { });

        window.CheckIntegrity();
        Assert.False(window.IntegrityIsProblem, window.IntegrityText);
        Assert.Contains($"Every record is signed (key {key.Fingerprint})", window.IntegrityText);

        // An older, unsigned file from another computer in the same folder and month.
        var month = window.SelectedMonth!;
        var time = DateTimeOffset.ParseExact(month + "-01 12:00", "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal);
        new AuditTrailStore(audit.Folder).Append(Record(0) with { Time = time, Computer = "OLDPC" });
        window.Reload();
        window.CheckIntegrity();

        Assert.False(window.IntegrityIsProblem, window.IntegrityText);
        Assert.Contains("before records were signed", window.IntegrityText);
        window.Detach();
    }
}
