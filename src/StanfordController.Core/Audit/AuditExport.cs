using System.Globalization;
using System.Text;

namespace StanfordController.Core.Audit;

/// <summary>
/// Audit records as tab-separated text, for downloading from the audit trail window: notes first (each on a line
/// starting "# ", such as the result of the integrity check), then a line of column headings, then one record per
/// line, oldest first. Tabs and line breaks inside values become spaces, so every record stays on one line.
/// </summary>
public static class AuditExport
{
    public const string FileExtension = ".txt";

    public static string ToTabSeparated(IEnumerable<AuditRecord> records, IEnumerable<string> notes)
    {
        var builder = new StringBuilder();
        foreach (var note in notes)
        {
            builder.Append("# ").Append(Clean(note)).Append("\r\n");
        }

        builder.Append(string.Join("\t", AuditTrailStore.Columns)).Append("\r\n");
        foreach (var r in records.OrderBy(r => r.Time))
        {
            string?[] fields =
            [
                r.Time.ToString(AuditTrailStore.TimeFormat, CultureInfo.InvariantCulture), r.User, r.Computer, r.Instrument, r.Serial,
                r.Address, r.Action, r.Setting, r.OldValue, r.NewValue, r.Reason, r.Details, r.Software, r.Hash,
            ];
            builder.Append(string.Join("\t", fields.Select(Clean))).Append("\r\n");
        }

        return builder.ToString();
    }

    private static string Clean(string? value) =>
        value is null ? string.Empty : value.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
}
