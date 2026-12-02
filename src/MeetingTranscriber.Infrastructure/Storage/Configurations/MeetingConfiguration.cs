using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class MeetingConfiguration : IEntityTypeConfiguration<Meeting>
{
    public void Configure(EntityTypeBuilder<Meeting> builder)
    {
        builder.ToTable("meetings", table =>
        {
            table.HasCheckConstraint(
                "ck_meetings_source_profile",
                $"source_profile IN ({WireNames<SourceProfile>.AsSqlList()})");
            table.HasCheckConstraint(
                "ck_meetings_lifecycle_state",
                $"lifecycle_state IN ({WireNames<LifecycleState>.AsSqlList()})");
            table.HasCheckConstraint(
                "ck_meetings_duration",
                "duration_ms IS NULL OR duration_ms >= 0");
            table.HasCheckConstraint(
                "ck_meetings_deleted_at",
                "(lifecycle_state = 'active') = (deleted_at IS NULL)");
        });

        builder.HasKey(entity => entity.Id);
        builder.HasIndex(entity => entity.StartedAt);
        builder.HasIndex(entity => new { entity.LifecycleState, entity.StartedAt });
    }
}
