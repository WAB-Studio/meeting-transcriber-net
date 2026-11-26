using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings.ActionItems;
using MeetingTranscriber.Domain.Meetings.People;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class ActionItemProgressConfiguration : IEntityTypeConfiguration<ActionItemProgress>
{
    public void Configure(EntityTypeBuilder<ActionItemProgress> builder)
    {
        builder.ToTable("action_item_progress", table =>
        {
            table.HasOrdinalCheck();
            table.HasCheckConstraint(
                "ck_action_item_progress_state",
                $"state IN ({WireNames<ActionItemState>.AsSqlList()})");
        });

        builder.HasKey(entity => new { entity.ExtractionRunId, entity.Ordinal });
        builder.HasIndex(entity => entity.State);
        builder.HasOne<ExtractionRun>().WithMany().HasForeignKey(entity => entity.ExtractionRunId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Person>().WithMany().HasForeignKey(entity => entity.OwnerPersonId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
