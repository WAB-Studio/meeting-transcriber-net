using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class SummaryConfiguration : IEntityTypeConfiguration<Summary>
{
    public void Configure(EntityTypeBuilder<Summary> builder)
    {
        builder.ToTable("summaries");
        builder.HasKey(entity => entity.Id);
        builder.HasIndex(entity => new { entity.MeetingId, entity.ExtractionRunId }).IsUnique();
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ExtractionRun>().WithMany().HasForeignKey(entity => entity.ExtractionRunId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
