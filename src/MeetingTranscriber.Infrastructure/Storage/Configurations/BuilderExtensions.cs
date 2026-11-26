using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Knowledge;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal static class BuilderExtensions
{
    public static void HasOrdinalCheck(this TableBuilder table) =>
        table.HasCheckConstraint($"ck_{table.Name}_ordinal", "ordinal >= 0");

    public static void HasExtractionPosition<TRow>(this EntityTypeBuilder<TRow> builder)
        where TRow : class, IExtractionPosition
    {
        builder.HasIndex(entity => new { entity.ExtractionRunId, entity.Ordinal }).IsUnique();
        builder.HasOne<ExtractionRun>().WithMany().HasForeignKey(entity => entity.ExtractionRunId)
            .OnDelete(DeleteBehavior.Cascade);
    }

    public static void ReferencesUtterance<TOwner>(this OwnedNavigationBuilder<TOwner, Citation> evidence)
        where TOwner : class =>
        evidence.HasOne<Utterance>().WithMany()
            .HasForeignKey(citation => new { citation.MeetingId, citation.UtteranceOrdinal })
            .HasPrincipalKey(utterance => new { utterance.MeetingId, utterance.Ordinal })
            .OnDelete(DeleteBehavior.NoAction);

    public static void HasProcessingJob<TRun>(this EntityTypeBuilder<TRun> builder)
        where TRun : class =>
        builder.HasOne<ProcessingJob>().WithMany()
            .HasForeignKey(nameof(TranscriptionRun.JobId))
            .OnDelete(DeleteBehavior.NoAction);
}
