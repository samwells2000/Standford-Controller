using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StanfordController.Core.Audit;

/// <summary>What an audit record is about. Short, because they appear in a column.</summary>
public static class AuditActions
{
    public const string Changed = "Changed";
    public const string SetupApplied = "Setup applied";
    public const string Reset = "Reset";
    public const string Recalled = "Recalled from memory";
    public const string SavedToMemory = "Saved to memory";
    public const string Triggered = "Triggered";
    public const string Armed = "Armed";
    public const string Command = "Command";
    public const string Connected = "Connected";
    public const string Disconnected = "Disconnected";
    public const string ConnectionLost = "Connection lost";
    public const string SelfTest = "Self test";
    public const string AutoCalibration = "Auto calibration";
    public const string StatusCleared = "Status cleared";
    public const string InterfaceReset = "Interface reset";
    public const string LocalControl = "Local control";
    public const string RemoteControl = "Remote control";
    public const string Lock = "Interface lock";
    public const string Fault = "Fault";
    public const string NotResponding = "Not responding";
    public const string RespondingAgain = "Responding again";
    public const string SetupSaved = "Setup saved";
    public const string SetupKept = "Instrument settings kept";
    public const string InstrumentAdded = "Instrument added";
    public const string InstrumentEdited = "Instrument edited";
    public const string InstrumentRemoved = "Instrument removed";
    public const string ChannelLabelled = "Channel labelled";
    public const string Undone = "Undone";
    public const string Redone = "Redone";
    public const string ScanStarted = "Delay scan started";
    public const string ScanEnded = "Delay scan ended";
    public const string SigningKey = "Signing key";
    public const string Exported = "Audit trail exported";
}

/// <summary>One entry in the audit trail: who did what to which instrument, when, and why.</summary>
public sealed record AuditRecord
{
    public DateTimeOffset Time { get; init; }

    /// <summary>The computer account, e.g. LAB\jsmith.</summary>
    public string User { get; init; } = string.Empty;

    public string Computer { get; init; } = string.Empty;

    /// <summary>The instrument's saved name.</summary>
    public string Instrument { get; init; } = string.Empty;

    public string? Serial { get; init; }

    public string? Address { get; init; }

    public string Action { get; init; } = string.Empty;

    public string? Setting { get; init; }

    public string? OldValue { get; init; }

    public string? NewValue { get; init; }

    /// <summary>The reason the user gave for the change, if any.</summary>
    public string? Reason { get; init; }

    public string? Details { get; init; }

    /// <summary>The program and version that made the record, e.g. "Tempo 1.0.21".</summary>
    public string Software { get; init; } = string.Empty;

    /// <summary>
    /// The record's seal, set when written: its signature with the computer's <see cref="AuditSigningKey"/> (128 hex digits),
    /// or in files from releases before records were signed, a SHA-256 hash (64 hex digits). Either covers this record and
    /// the seal of the record before it in the same file.
    /// </summary>
    public string? Hash { get; init; }
}

/// <summary>The result of checking one audit trail file for altered, inserted or deleted records.</summary>
/// <param name="Records">The records checked, not counting the "Signing key" records that say which key signed them.</param>
/// <param name="SigningKeys">Fingerprints of the keys the file's records are signed with, in order.</param>
/// <param name="UnsignedRecords">Records sealed only with a hash, by a release from before records were signed.</param>
public sealed record AuditIntegrity(string File, int Records, bool IsIntact, int? FirstBadLine, string Message,
    IReadOnlyList<string>? SigningKeys = null, int UnsignedRecords = 0)
{
    /// <summary>Every record is signed, so none can have been rewritten along with the seals after it.</summary>
    public bool IsFullySigned => Records > 0 && UnsignedRecords == 0;
}

/// <summary>
/// The audit trail on disk: one CSV file per computer per month, one record per line. Every record ends with a seal over
/// itself and the seal of the record before it, so a record that is changed, inserted or deleted breaks the chain from
/// that point on and <see cref="Verify"/> finds it. With a <paramref name="signingKey"/>, the seal is a signature that only
/// Tempo can make, so the chain cannot be rebuilt after an edit either; the public key is recorded in the file (a
/// "Signing key" record) so any computer can check it. Files are only ever appended to, and are marked read-only
/// between writes so they are not changed by accident. The files open in a spreadsheet.
/// </summary>
public sealed class AuditTrailStore(string folder, AuditSigningKey? signingKey = null)
{
    public const string FilePrefix = "Tempo audit trail ";
    public const string FileExtension = ".csv";
    public const string TimeFormat = "yyyy-MM-dd HH:mm:ss.fff zzz";

    public static readonly IReadOnlyList<string> Columns =
    [
        "Time", "User", "Computer", "Instrument", "Serial number", "Address", "Action", "Setting",
        "Old value", "New value", "Reason", "Details", "Software", "Record hash",
    ];

    private const string FirstHash = "0000000000000000000000000000000000000000000000000000000000000000";
    private const string KeyPrefix = "ECDSA P-256 public key ";
    private const int HashLength = 64;
    private const int SignatureLength = 128;
    private static readonly string Header = string.Join(",", Columns);
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string Folder { get; } = Path.GetFullPath(folder);

    /// <summary>The key new records are signed with, or null to seal them with a hash only.</summary>
    public AuditSigningKey? SigningKey { get; } = signingKey;

    /// <summary>e.g. "Tempo audit trail 2026-10 LABPC1.csv". Each computer writes its own file.</summary>
    public string FilePathFor(DateTimeOffset time, string computer) =>
        Path.Combine(Folder, $"{FilePrefix}{time.ToString("yyyy-MM", Inv)} {SafeFileName(computer)}{FileExtension}");

    /// <summary>The audit trail files in the folder, newest month first.</summary>
    public IReadOnlyList<string> Files() =>
        Directory.Exists(Folder)
            ? Directory.EnumerateFiles(Folder, FilePrefix + "*" + FileExtension).OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToList()
            : [];

    /// <summary>The months that have records, e.g. "2026-10", newest first.</summary>
    public IReadOnlyList<string> Months() =>
        Files().Select(MonthOf).OfType<string>().Distinct().OrderDescending(StringComparer.Ordinal).ToList();

    /// <summary>"2026-10" for "Tempo audit trail 2026-10 LABPC1.csv".</summary>
    public static string? MonthOf(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return name.Length >= FilePrefix.Length + 7 && name.StartsWith(FilePrefix, StringComparison.Ordinal)
            ? name.Substring(FilePrefix.Length, 7)
            : null;
    }

    /// <summary>Every record from every computer for one month, oldest first.</summary>
    public IReadOnlyList<AuditRecord> ReadMonth(string month) =>
        Files().Where(f => MonthOf(f) == month).SelectMany(ReadFile).OrderBy(r => r.Time).ToList();

    /// <summary>
    /// Appends a record to this computer's file for the record's month, chained to the last record in that file.
    /// Waits briefly if another program has the file open. Throws <see cref="IOException"/> or
    /// <see cref="UnauthorizedAccessException"/> if it cannot be written.
    /// </summary>
    public AuditRecord Append(AuditRecord record)
    {
        Directory.CreateDirectory(Folder);
        var path = FilePathFor(record.Time, record.Computer);
        AuditRecord written;
        using (var stream = OpenExclusive(path))
        {
            string previous;
            string? fileKey = null;
            if (stream.Length == 0)
            {
                stream.Write(Encoding.UTF8.GetPreamble());
                Write(stream, Header + "\r\n");
                previous = FirstHash;
            }
            else
            {
                var lines = ReadAllLines(stream, out var endsWithNewLine);
                previous = (lines.Count > 0 ? SealOf(lines[^1]) : null) ?? FirstHash;
                fileKey = lines.Select(KeyAnnouncedBy).LastOrDefault(k => k is not null);
                stream.Seek(0, SeekOrigin.End);
                if (!endsWithNewLine)
                {
                    // An earlier write was cut short: start the new record on a line of its own.
                    Write(stream, "\r\n");
                }
            }

            // The first record signed with this key in the file says which key it is, so the file can be checked anywhere.
            if (SigningKey is { } key && fileKey != key.PublicKey)
            {
                previous = WriteRecord(stream, new AuditRecord
                {
                    Time = record.Time,
                    User = record.User,
                    Computer = record.Computer,
                    Action = AuditActions.SigningKey,
                    Details = $"{KeyPrefix}{key.PublicKey}; fingerprint {key.Fingerprint}",
                    Software = record.Software,
                }, previous);
            }

            var seal = WriteRecord(stream, record, previous);
            stream.Flush(flushToDisk: true);
            written = record with { Hash = seal };
        }

        TrySetReadOnly(path, true);
        return written;
    }

    /// <summary>
    /// Reads the records in one file, skipping lines that are not complete records and the "Signing key" records that
    /// say which key the records after them are signed with (<see cref="Verify"/> uses those).
    /// </summary>
    public static IReadOnlyList<AuditRecord> ReadFile(string path)
    {
        var records = new List<AuditRecord>();
        foreach (var line in ReadLines(path).Skip(1))
        {
            var fields = SplitCsv(line);
            if (fields.Count != Columns.Count
                || fields[6] == AuditActions.SigningKey
                || !DateTimeOffset.TryParseExact(fields[0], TimeFormat, Inv, DateTimeStyles.None, out var time))
            {
                continue;
            }

            records.Add(new AuditRecord
            {
                Time = time,
                User = fields[1],
                Computer = fields[2],
                Instrument = fields[3],
                Serial = NullIfEmpty(fields[4]),
                Address = NullIfEmpty(fields[5]),
                Action = fields[6],
                Setting = NullIfEmpty(fields[7]),
                OldValue = NullIfEmpty(fields[8]),
                NewValue = NullIfEmpty(fields[9]),
                Reason = NullIfEmpty(fields[10]),
                Details = NullIfEmpty(fields[11]),
                Software = fields[12],
                Hash = NullIfEmpty(fields[13]),
            });
        }

        return records;
    }

    /// <summary>
    /// Checks that no record in the file has been changed, and none inserted or deleted before the last one, by checking
    /// every record's signature (or, in files from before records were signed, recomputing the chain of hashes).
    /// Deleting records from the end of a file leaves the chain intact. An unsigned record after a signed one counts as
    /// a change: Tempo never writes one.
    /// </summary>
    public static AuditIntegrity Verify(string path)
    {
        var name = Path.GetFileName(path);
        var lines = ReadLines(path);
        if (lines.Count == 0 || lines[0] != Header)
        {
            return new AuditIntegrity(name, 0, false, 1, $"{name}: the first line is not the audit trail's column headings.");
        }

        var previous = FirstHash;
        var count = 0;
        var unsigned = 0;
        string? key = null;
        var keys = new List<string>();
        for (var i = 1; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Length == 0)
            {
                continue;
            }

            var seal = SealOf(line);
            var body = seal is null ? string.Empty : line[..^(seal.Length + 1)];
            var intact = false;
            string? announced = null;
            if (seal?.Length == HashLength && key is null)
            {
                intact = ComputeHash(previous, body) == seal;
                unsigned += intact ? 1 : 0;
            }
            else if (seal?.Length == SignatureLength)
            {
                announced = KeyAnnouncedBy(line);
                intact = (announced ?? key) is { } signer && AuditSigningKey.Verify(signer, previous + "\n" + body, seal);
                if (intact && announced is not null && announced != key)
                {
                    key = announced;
                    keys.Add(AuditSigningKey.FingerprintOf(announced));
                }
            }

            if (!intact)
            {
                return new AuditIntegrity(name, count, false, i + 1,
                    $"{name}, line {i + 1}: this record has been changed, or a record before it has been added or removed.",
                    keys, unsigned);
            }

            previous = seal!;
            count += announced is null ? 1 : 0; // a "Signing key" record is part of the chain, not a change to report
        }

        var keyText = keys.Count == 1 ? $"key {keys[0]}" : $"keys {string.Join(", ", keys)}";
        var message = count == 0 ? $"{name}: no records."
            : unsigned == 0 ? $"{name}: all {count} records are intact and signed ({keyText})."
            : unsigned == count ? $"{name}: all {count} records are intact, but they were written before records were signed, " +
                                  "so a record rewritten together with every seal after it would not be found."
            : $"{name}: all {count} records are intact. The first {unsigned} were written before records were signed; " +
              $"the {count - unsigned} after them are signed ({keyText}).";
        return new AuditIntegrity(name, count, true, null, message, keys, unsigned);
    }

    private static IEnumerable<string?> Fields(AuditRecord r) =>
    [
        r.Time.ToString(TimeFormat, Inv), r.User, r.Computer, r.Instrument, r.Serial, r.Address, r.Action, r.Setting,
        r.OldValue, r.NewValue, r.Reason, r.Details, r.Software,
    ];

    /// <summary>One line per record: line breaks become "; ". Text a spreadsheet would run as a formula is defused.</summary>
    private static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        value = value.Replace("\r\n", "; ").Replace('\r', ' ').Replace("\n", "; ");
        if (value[0] == '-')
        {
            value = "−" + value[1..]; // a minus sign, not a hyphen-minus, so "-0.8 V" is not taken as a formula
        }
        else if (value[0] is '=' or '+' or '@' or '\t')
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"']) >= 0 || value != value.Trim()
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }

    private static List<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(c);
            }
        }

        fields.Add(field.ToString());
        return fields;
    }

    /// <summary>Writes one record sealed to <paramref name="previous"/>; returns its seal.</summary>
    private string WriteRecord(Stream stream, AuditRecord record, string previous)
    {
        var body = string.Join(",", Fields(record).Select(Escape));
        var seal = SigningKey is { } key ? key.Sign(previous + "\n" + body) : ComputeHash(previous, body);
        Write(stream, body + "," + seal + "\r\n");
        return seal;
    }

    /// <summary>The public key a "Signing key" record announces, or null if the line is not one.</summary>
    private static string? KeyAnnouncedBy(string line)
    {
        if (SealOf(line) is not { Length: SignatureLength } seal)
        {
            return null;
        }

        var fields = SplitCsv(line[..^(seal.Length + 1)]);
        if (fields.Count != Columns.Count - 1 || fields[6] != AuditActions.SigningKey || !fields[11].StartsWith(KeyPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var key = fields[11][KeyPrefix.Length..];
        var end = key.IndexOf(';');
        return end < 0 ? key : key[..end];
    }

    private static string ComputeHash(string previous, string body) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(previous + "\n" + body)));

    /// <summary>The seal (a hash or a signature) at the end of a record line, or null if the line does not end with one.</summary>
    private static string? SealOf(string line)
    {
        foreach (var length in new[] { SignatureLength, HashLength })
        {
            if (line.Length > length + 1 && line[^(length + 1)] == ',' && line[^length..].All(char.IsAsciiHexDigitLower))
            {
                return line[^length..];
            }
        }

        return null;
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return safe.Length == 0 ? "computer" : safe;
    }

    private static void Write(Stream stream, string text) => stream.Write(Encoding.UTF8.GetBytes(text));

    /// <summary>The file's non-blank lines (header included), read through the stream that holds it open.</summary>
    private static List<string> ReadAllLines(FileStream stream, out bool endsWithNewLine)
    {
        stream.Seek(0, SeekOrigin.Begin);
        string text;
        using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true))
        {
            text = reader.ReadToEnd();
        }

        endsWithNewLine = text.EndsWith('\n');
        return text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
    }

    private static List<string> ReadLines(string path)
    {
        using var stream = Retry(() => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    private static FileStream OpenExclusive(string path)
    {
        TrySetReadOnly(path, false);
        return Retry(() => new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
    }

    /// <summary>Another program (Tempo on this computer, a viewer, a backup) may have the file open for a moment.</summary>
    private static FileStream Retry(Func<FileStream> open)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return open();
            }
            catch (IOException ex) when (attempt < 20 && ex is not (FileNotFoundException or DirectoryNotFoundException))
            {
                Thread.Sleep(100);
            }
        }
    }

    private static void TrySetReadOnly(string path, bool readOnly)
    {
        try
        {
            if (!File.Exists(path))
            {
                return;
            }

            var attributes = File.GetAttributes(path);
            var updated = readOnly ? attributes | FileAttributes.ReadOnly : attributes & ~FileAttributes.ReadOnly;
            if (updated != attributes)
            {
                File.SetAttributes(path, updated);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Marking the file read-only is a courtesy; the hash chain is what protects it.
        }
    }
}
