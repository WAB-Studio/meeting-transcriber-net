namespace MeetingTranscriber.App.Services;

public sealed class CrashRecord
{
    public const string FileName = "crash-record.log";

    public const int LongestMessage = 500;

    public const long LongestFile = 256 * 1024;

    private const int LongestChain = 5;

    private readonly object _gate = new();
    private Exception? _last;

    public CrashRecord(FileInfo location)
    {
        ArgumentNullException.ThrowIfNull(location);
        Location = location;
    }

    public FileInfo Location { get; }

    public static CrashRecord OfThisUser() => new(new FileInfo(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MeetingTranscriber",
        FileName)));

    public void Write(string where, Exception exception, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(where);
        ArgumentNullException.ThrowIfNull(exception);

        try
        {
            lock (_gate)
            {
                if (ReferenceEquals(_last, exception))
                {
                    return;
                }

                _last = exception;

                Location.Directory?.Create();

                if (File.Exists(Location.FullName) && new FileInfo(Location.FullName).Length > LongestFile)
                {
                    File.Move(Location.FullName, Location.FullName + ".1", overwrite: false);
                }

                File.AppendAllText(Location.FullName, Entry(where, exception, at));
            }
        }
        catch (Exception)
        {
        }
    }

    public void Guard(string where, Action body)
    {
        ArgumentNullException.ThrowIfNull(body);

        try
        {
            body();
        }
        catch (Exception thrown) when (NoteAndLetItGoOn(where, thrown))
        {
            throw;
        }
    }

    private bool NoteAndLetItGoOn(string where, Exception thrown)
    {
        Write(where, thrown, TimeProvider.System.GetUtcNow());
        return false;
    }

    public static string Entry(string where, Exception exception, DateTimeOffset at)
    {
        var text = new System.Text.StringBuilder()
            .Append(at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture))
            .Append("  ")
            .AppendLine(where);

        var current = exception;
        for (var depth = 0; current is not null && depth < LongestChain; depth++)
        {
            var message = current.Message.Length > LongestMessage
                ? current.Message[..LongestMessage] + "…"
                : current.Message;

            text.Append(depth == 0 ? string.Empty : "--- caused by ")
                .Append(current.GetType().FullName)
                .Append(": ")
                .AppendLine(message)
                .AppendLine(current.StackTrace ?? "(no stack)");

            current = current.InnerException;
        }

        return text.AppendLine().ToString();
    }
}
