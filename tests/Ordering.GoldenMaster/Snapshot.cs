using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace eShop.Ordering.GoldenMaster;

// A minimal approval check: the recorded JSON must equal Snapshots/<test>.verified.json. On a difference, or when no
// snapshot exists yet, it writes <test>.received.json next to it and fails. Accept a change by reading the diff and
// renaming .received.json to .verified.json in the same commit as the change that caused it; never to go green.
public static partial class Snapshot
{
    public static void Match(string json, [CallerMemberName] string test = "", [CallerFilePath] string callerFile = "")
    {
        var folder = Path.Combine(RepositoryRoot(), "tests", "Ordering.GoldenMaster", "Snapshots");
        Directory.CreateDirectory(folder);
        var name = $"{Path.GetFileNameWithoutExtension(callerFile)}.{test}";
        var verified = Path.Combine(folder, name + ".verified.json");
        var received = Path.Combine(folder, name + ".received.json");

        var actual = Scrub(json);
        if (File.Exists(verified) && Normalize(File.ReadAllText(verified)) == actual)
        {
            File.Delete(received);
            return;
        }

        // Same line endings as the approved file (a checkout may have CRLF), so a plain diff shows only real changes.
        var verifiedUsesCrLf = File.Exists(verified) && File.ReadAllText(verified).Contains("\r\n", StringComparison.Ordinal);
        File.WriteAllText(received, verifiedUsesCrLf ? actual.Replace("\n", "\r\n", StringComparison.Ordinal) : actual);
        Assert.Fail(File.Exists(verified)
            ? $"Behaviour changed: compare {received} with {verified}. If the change is intended, explain it and rename the received file."
            : $"No snapshot yet: review {received} and rename it to {Path.GetFileName(verified)}.");
    }

    // Only values that are random per run and say nothing about behaviour are replaced: generated GUIDs by a
    // numbered placeholder in order of first appearance (equal ids stay equal), and the trace id of a problem
    // response. Timestamps come from the system clock in the domain (order and event dates); they all become one
    // placeholder, because two values from the same clock tick would otherwise sometimes compare equal.
    private static string Scrub(string json)
    {
        var text = Normalize(json);
        text = TraceId().Replace(text, "\"traceId\": \"{scrubbed}\"");
        text = Numbered(text, Guid(), "Guid");
        text = Timestamp().Replace(text, "{clock}");
        return text;
    }

    private static string Numbered(string text, Regex pattern, string label)
    {
        var seen = new Dictionary<string, int>();
        return pattern.Replace(text, m =>
        {
            if (!seen.TryGetValue(m.Value, out var number))
            {
                number = seen.Count + 1;
                seen[m.Value] = number;
            }

            return $"{label}_{number}";
        });
    }

    // From the build output up to the folder holding eShop.slnx; not the caller's source path, which a build may remap.
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "eShop.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Could not locate the eShop repository root.");
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n").TrimEnd() + "\n";

    [GeneratedRegex("\"traceId\": \"[^\"]*\"")]
    private static partial Regex TraceId();

    [GeneratedRegex("(?<![0-9a-fA-F-])(?!00000000-0000-0000-0000-)[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}(?![0-9a-fA-F-])")]
    private static partial Regex Guid();

    [GeneratedRegex(@"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})?")]
    private static partial Regex Timestamp();
}
