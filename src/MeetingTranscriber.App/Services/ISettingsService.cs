using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Export;

namespace MeetingTranscriber.App.Services;

public interface ISettingsService
{
    UtcTimestamp Now();

    CorpusPreferences Read(DirectoryInfo root);

    bool IsMeMissing(CorpusFolder? corpus);

    bool HoldsACorpus(DirectoryInfo root);

    CorpusFolder Inspect(DirectoryInfo folder);

    Task ChooseCorpusAsync(DirectoryInfo folder);

    Task MoveCorpusAsync(DirectoryInfo from, DirectoryInfo to);

    Task SaveAsync(DirectoryInfo root, Action<CorpusSettings, UtcTimestamp> write);

    Task KeepMeAsync(DirectoryInfo root, string name);

    Task<CorpusExportResult> ExportAsync(DirectoryInfo root, string into, IReadOnlySet<ExportKind> kinds, UtcTimestamp at);
}
