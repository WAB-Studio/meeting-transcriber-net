using System.Text.Json;
using System.Text.Json.Serialization;

using MeetingTranscriber.Domain.Meetings.Settings;
using MeetingTranscriber.Domain.Time;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Storage;

public sealed record LastExport(UtcTimestamp At, IReadOnlyList<ExportKind> Kinds, int Meetings, string Folder);

public sealed class CorpusSettings(CorpusDbContext context)
{
    public const string AfterARecordingKey = "after-a-recording";

    public const string SummaryModelKey = "summary-model";

    public const string SummaryEffortKey = "summary-effort";

    public const string SuggestLabelsKey = "suggest-labels";

    public const string LastExportKey = "last-export";

    public const string WordsSaidRightKey = "words-said-right";

    public PostRecordingAction WhenARecordingEnds() => Choice(AfterARecordingKey, PostRecordingAction.DoNothing);

    public void WhenARecordingEnds(PostRecordingAction chosen, UtcTimestamp at) =>
        Put(AfterARecordingKey, WireNames<PostRecordingAction>.Of(chosen), at);

    public SummaryModel SummaryModel() => Choice(SummaryModelKey, Domain.Meetings.Settings.SummaryModel.Sonnet);

    public void SummaryModel(SummaryModel chosen, UtcTimestamp at) =>
        Put(SummaryModelKey, WireNames<SummaryModel>.Of(chosen), at);

    public SummaryEffort SummaryEffort() => Choice(SummaryEffortKey, Domain.Meetings.Settings.SummaryEffort.High);

    public void SummaryEffort(SummaryEffort chosen, UtcTimestamp at) =>
        Put(SummaryEffortKey, WireNames<SummaryEffort>.Of(chosen), at);

    // On unless turned off: each suggestion is a Claude Code run on the owner's plan.
    public bool SuggestsLabels() => Stored(SuggestLabelsKey)?.Value != "off";

    public void SuggestsLabels(bool chosen, UtcTimestamp at) => Put(SuggestLabelsKey, chosen ? "on" : "off", at);

    public LastExport? GetLastExport()
    {
        var stored = Stored(LastExportKey);
        if (stored is null)
        {
            return null;
        }

        var row = JsonSerializer.Deserialize<StoredExport>(stored.Value)!;
        return new LastExport(
            stored.UpdatedAt, [.. row.Kinds.Select(WireNames<ExportKind>.Parse)], row.Meetings, row.Folder);
    }

    public void Exported(LastExport export) => Put(
        LastExportKey,
        JsonSerializer.Serialize(new StoredExport(
            [.. export.Kinds.Select(WireNames<ExportKind>.Of)], export.Meetings, export.Folder)),
        export.At);

    public IReadOnlyList<string> CorrectSpellings() =>
        Stored(WordsSaidRightKey) is { } stored ? JsonSerializer.Deserialize<string[]>(stored.Value)! : [];

    public void AddCorrectSpelling(string word, UtcTimestamp at)
    {
        var words = CorrectSpellings().ToList();
        var said = word.ToLowerInvariant();
        if (!words.Contains(said, StringComparer.Ordinal))
        {
            words.Add(said);
        }

        Put(WordsSaidRightKey, JsonSerializer.Serialize(words), at);
    }

    private Setting? Stored(string key) =>
        context.Settings.AsNoTracking().FirstOrDefault(setting => setting.Key == key);

    private T Choice<T>(string key, T fallback)
        where T : struct, Enum =>
        Stored(key) is { } stored && WireNames<T>.FromWire.TryGetValue(stored.Value, out var chosen) ? chosen : fallback;

    private void Put(string key, string value, UtcTimestamp at)
    {
        var stored = context.Settings.FirstOrDefault(setting => setting.Key == key);
        if (stored is null)
        {
            context.Settings.Add(new Setting { Key = key, Value = value, UpdatedAt = at });
        }
        else
        {
            stored.Value = value;
            stored.UpdatedAt = at;
        }

        context.SaveChanges();
    }

    private sealed record StoredExport(
        [property: JsonPropertyName("kinds")] IReadOnlyList<string> Kinds,
        [property: JsonPropertyName("meetings")] int Meetings,
        [property: JsonPropertyName("folder")] string Folder);
}
