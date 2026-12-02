using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class UtteranceConfiguration : IEntityTypeConfiguration<Utterance>
{
    public void Configure(EntityTypeBuilder<Utterance> builder)
    {
        builder.ToTable("utterances", table =>
        {
            table.HasCheckConstraint("ck_utterances_channel", "channel IS NULL OR channel IN (0, 1)");
            table.HasCheckConstraint("ck_utterances_span", "start_ms >= 0 AND end_ms >= start_ms");
            table.HasCheckConstraint("ck_utterances_ordinal", "ordinal >= 0");
            table.HasCheckConstraint(
                "ck_utterances_confidence",
                "confidence IS NULL OR (confidence >= 0.0 AND confidence <= 1.0)");
        });

        builder.HasKey(entity => entity.Id);
        builder.HasAlternateKey(entity => new { entity.MeetingId, entity.Ordinal });
        builder.HasIndex(entity => new { entity.MeetingId, entity.Start });
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
