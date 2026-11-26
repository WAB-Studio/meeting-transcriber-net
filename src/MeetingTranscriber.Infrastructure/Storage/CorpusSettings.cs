using System.Text.Json;
using System.Text.Json.Serialization;

using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Storage;

public sealed record LastExport(UtcTimestamp At, IReadOnlyList<ExportKind> Kinds, int Meetings, string Folder);

public sealed class CorpusSettings(CorpusDbContext context)
{
    public const string AfterARecordingKey = "after-a-recording";

    public PostRecordingAction WhenARecordingEnds()
    {
        var stored = context.Settings
            .AsNoTracking()
            .FirstOrDefault(setting => setting.Key == AfterARecordingKey)?
            .Value;

        return stored is not null
            && WireNames<PostRecordingAction>.FromWire.TryGetValue(stored, out var settled)
            ? settled
            : PostRecordingAction.DoNothing;
    }

    public void WhenARecordingEnds(PostRecordingAction chosen, UtcTimestamp at)
    {
        var wire = WireNames<PostRecordingAction>.Of(chosen);
        var stored = context.Settings.FirstOrDefault(setting => setting.Key == AfterARecordingKey);

        if (stored is null)
        {
            context.Settings.Add(new Setting
            {
                Key = AfterARecordingKey,
                Value = wire,
                UpdatedAt = at,
            });
        }
        else
        {
            stored.Value = wire;
            stored.UpdatedAt = at;
        }

        context.SaveChanges();
    }

    public const string SummaryModelKey = "summary-model";

    public SummaryModel SummaryModel()
    {
        var stored = context.Settings
            .AsNoTracking()
            .FirstOrDefault(setting => setting.Key == SummaryModelKey)?
            .Value;

        return stored is not null
            && WireNames<SummaryModel>.FromWire.TryGetValue(stored, out var chosen)
            ? chosen
            : Domain.Meetings.SummaryModel.Sonnet;
    }

    public void SummaryModel(SummaryModel chosen, UtcTimestamp at)
    {
        var wire = WireNames<SummaryModel>.Of(chosen);
        var stored = context.Settings.FirstOrDefault(setting => setting.Key == SummaryModelKey);

        if (stored is null)
        {
            context.Settings.Add(new Setting
            {
                Key = SummaryModelKey,
                Value = wire,
                UpdatedAt = at,
            });
        }
        else
        {
            stored.Value = wire;
            stored.UpdatedAt = at;
        }

        context.SaveChanges();
    }

    public const string SummaryEffortKey = "summary-effort";

    public SummaryEffort SummaryEffort()
    {
        var stored = context.Settings
            .AsNoTracking()
            .FirstOrDefault(setting => setting.Key == SummaryEffortKey)?
            .Value;

        return stored is not null
            && WireNames<SummaryEffort>.FromWire.TryGetValue(stored, out var chosen)
            ? chosen
            : Domain.Meetings.SummaryEffort.High;
    }

    public void SummaryEffort(SummaryEffort chosen, UtcTimestamp at)
    {
        var wire = WireNames<SummaryEffort>.Of(chosen);
        var stored = context.Settings.FirstOrDefault(setting => setting.Key == SummaryEffortKey);

        if (stored is null)
        {
            context.Settings.Add(new Setting
            {
                Key = SummaryEffortKey,
                Value = wire,
                UpdatedAt = at,
            });
        }
        else
        {
            stored.Value = wire;
            stored.UpdatedAt = at;
        }

        context.SaveChanges();
    }

    public const string LastExportKey = "last-export";

    public LastExport? LastExportMade()
    {
        var stored = context.Settings
            .AsNoTracking()
            .FirstOrDefault(setting => setting.Key == LastExportKey);

        if (stored is null)
        {
            return null;
        }

        try
        {
            var row = JsonSerializer.Deserialize<StoredExport>(stored.Value);
            if (row?.Kinds is null
                || row.Folder is null
                || row.Meetings is not { } meetings
                || row.Kinds.Any(kind => !WireNames<ExportKind>.FromWire.ContainsKey(kind)))
            {
                return null;
            }

            return new LastExport(
                stored.UpdatedAt,
                [.. row.Kinds.Select(WireNames<ExportKind>.Parse)],
                meetings,
                row.Folder);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Exported(LastExport export)
    {
        ArgumentNullException.ThrowIfNull(export);

        var value = JsonSerializer.Serialize(new StoredExport(
            [.. export.Kinds.Select(WireNames<ExportKind>.Of)],
            export.Meetings,
            export.Folder));

        var stored = context.Settings.FirstOrDefault(setting => setting.Key == LastExportKey);

        if (stored is null)
        {
            context.Settings.Add(new Setting
            {
                Key = LastExportKey,
                Value = value,
                UpdatedAt = export.At,
            });
        }
        else
        {
            stored.Value = value;
            stored.UpdatedAt = export.At;
        }

        context.SaveChanges();
    }

    public const string WordsSaidRightKey = "words-said-right";

    public IReadOnlyList<string> WordsSaidRight()
    {
        var stored = context.Settings
            .AsNoTracking()
            .FirstOrDefault(setting => setting.Key == WordsSaidRightKey);

        return stored is null ? [] : Read(stored.Value);
    }

    public void SayItIsRight(string word, UtcTimestamp at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(word);

        var stored = context.Settings.FirstOrDefault(setting => setting.Key == WordsSaidRightKey);
        var words = stored is null ? [] : Read(stored.Value).ToList();

        var said = word.ToLowerInvariant();
        if (!words.Contains(said, StringComparer.Ordinal))
        {
            words.Add(said);
        }

        var value = JsonSerializer.Serialize(words);
        if (stored is null)
        {
            context.Settings.Add(new Setting
            {
                Key = WordsSaidRightKey,
                Value = value,
                UpdatedAt = at,
            });
        }
        else
        {
            stored.Value = value;
            stored.UpdatedAt = at;
        }

        context.SaveChanges();
    }

    private static IReadOnlyList<string> Read(string stored)
    {
        try
        {
            return JsonSerializer.Deserialize<string[]>(stored) is { } words && words.All(word => word is not null)
                ? words
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private sealed record StoredExport(
        [property: JsonPropertyName("kinds")] IReadOnlyList<string>? Kinds,
        [property: JsonPropertyName("meetings")] int? Meetings,
        [property: JsonPropertyName("folder")] string? Folder);
}
