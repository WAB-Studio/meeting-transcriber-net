using MeetingTranscriber.Domain.Meetings.Settings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Export;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.App.Services;

public sealed record CorpusPreferences(PostRecordingAction PostRecordingAction, SummaryModel Model, SummaryEffort Effort, bool SuggestsLabels, string Me, LastExport? LastExport)
{
    public static readonly CorpusPreferences Default = new(PostRecordingAction.DoNothing, SummaryModel.Sonnet, SummaryEffort.High, true, string.Empty, null);
}

public sealed class SettingsService(ApplicationHome home, TimeProvider clock) : ISettingsService
{
    private readonly SemaphoreSlim _writes = new(1, 1);

    public UtcTimestamp Now() => UtcTimestamp.From(clock.GetUtcNow());

    public CorpusPreferences Read(DirectoryInfo root)
    {
        if (!CorpusDatabase.HoldsACorpus(root))
        {
            return CorpusPreferences.Default;
        }

        using var context = CorpusDatabase.Open(root);
        var settings = new CorpusSettings(context);
        return new CorpusPreferences(
            settings.WhenARecordingEnds(),
            settings.SummaryModel(),
            settings.SummaryEffort(),
            settings.SuggestsLabels(),
            new PersonRepository(context, clock).Me()?.DisplayName ?? string.Empty,
            settings.GetLastExport());
    }

    public bool IsMeMissing(CorpusFolder? corpus)
    {
        try
        {
            return corpus?.Folder is { } folder && Read(folder).Me.Length == 0;
        }
        catch (Exception unread) when (ScreenFailures.Reportable(unread))
        {
            return false;
        }
    }

    public bool HoldsACorpus(DirectoryInfo root) => CorpusDatabase.HoldsACorpus(root);

    public CorpusFolder Inspect(DirectoryInfo folder) => CorpusLocation.Inspect(folder);

    public Task ChooseCorpusAsync(DirectoryInfo folder) => Task.Run(() => home.Corpus.Choose(folder));

    // The copy is proven whole before the setting points at it; until then the old corpus stays the one in use.
    public Task MoveCorpusAsync(DirectoryInfo from, DirectoryInfo to) => Task.Run(() => CorpusMove.Copy(from, to, () => home.Corpus.Choose(to)));

    public Task SaveAsync(DirectoryInfo root, Action<CorpusSettings, UtcTimestamp> write) =>
        WriteAsync(root, context => write(new CorpusSettings(context), Now()));

    public Task KeepMeAsync(DirectoryInfo root, string name) =>
        WriteAsync(root, context => new PersonRepository(context, clock).SetMe(name));

    public async Task<CorpusExportResult> ExportAsync(DirectoryInfo root, string into, IReadOnlySet<ExportKind> kinds, UtcTimestamp at)
    {
        CorpusExportResult? exported = null;
        await WriteAsync(root, context => exported = CorpusExport.Into(context, into, kinds, TimeZoneInfo.Local, at));
        return exported!;
    }

    private async Task WriteAsync(DirectoryInfo root, Action<CorpusDbContext> write)
    {
        await _writes.WaitAsync();
        try
        {
            await Task.Run(() =>
            {
                root.Create();
                using var context = CorpusDatabase.OpenMigrated(root);
                write(context);
            });
        }
        finally
        {
            _writes.Release();
        }
    }
}
