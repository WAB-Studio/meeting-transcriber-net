using System.IO;

using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.UiProbe;

// The probe's own application home, %USERPROFILE%\MeetingTranscriber.ui-probe, handed to the
// application on its launch line (ApplicationHome). Nothing under the owner's
// %USERPROFILE%\MeetingTranscriber is read or moved, so a killed probe leaves nothing to put back.
// One per machine: two sessions at once would be two writers over one SQLite file.
internal sealed class ProbeCorpus
{
    private const string FolderName = CorpusLocation.ApplicationFolderName + ".ui-probe";

    private const string RefusedFolderName = CorpusLocation.ApplicationFolderName + ".ui-probe.refused";

    private readonly DirectoryInfo _home;

    private ProbeCorpus(DirectoryInfo home) => _home = home;

    internal string Folder => _home.FullName;

    internal string LaunchArguments => ApplicationHome.LaunchArgumentsFor(_home);

    internal string Description =>
        $"its home is {_home.FullName}; nothing under %USERPROFILE%\\{CorpusLocation.ApplicationFolderName} "
        + "is read or written; the Deepgram key is shared";

    // So only the launch about to start can confirm the home.
    internal void ClearReport() => ApplicationHome.Under(_home).ForgetReport();

    internal bool IsReported() => ApplicationHome.Under(_home).HasBeenReported();

    // The application refuses a home with no corpus, so one is made before the first launch.
    internal static ProbeCorpus Create()
    {
        var home = Home(FolderName);
        CreateCorpus(home);

        return new ProbeCorpus(home);
    }

    // A home whose pointer names a folder that no longer holds a corpus, so the launch shows the
    // refused-corpus screen. The pointer is chosen while the corpus exists (Choose refuses an empty
    // folder), then the files go.
    internal static ProbeCorpus CreateRefused()
    {
        var home = Home(RefusedFolderName);
        var corpus = new DirectoryInfo(Path.Combine(home.FullName, "corpus"));
        CreateCorpus(corpus);

        ApplicationHome.Under(home).Corpus.Choose(corpus);
        CorpusDatabase.ClearPoolsFor(corpus);

        var database = CorpusDatabase.PathIn(corpus);
        foreach (var file in new[] { database, database + "-wal", database + "-shm" })
        {
            File.Delete(file);
        }

        return new ProbeCorpus(home);
    }

    private static DirectoryInfo Home(string name) =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name));

    // The pool is cleared so this process does not hold the file for the rest of the session.
    private static void CreateCorpus(DirectoryInfo folder)
    {
        folder.Create();

        using (CorpusDatabase.OpenMigrated(folder))
        {
        }

        CorpusDatabase.ClearPoolsFor(folder);
    }
}
