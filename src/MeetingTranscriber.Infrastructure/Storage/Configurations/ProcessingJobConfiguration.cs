using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class ProcessingJobConfiguration : IEntityTypeConfiguration<ProcessingJob>
{
    public void Configure(EntityTypeBuilder<ProcessingJob> builder)
    {
        builder.ToTable("processing_jobs", table =>
        {
            table.HasCheckConstraint("ck_processing_jobs_kind", $"kind IN ({WireNames<JobKind>.AsSqlList()})");
            table.HasCheckConstraint("ck_processing_jobs_state", $"state IN ({WireNames<JobState>.AsSqlList()})");
            table.HasCheckConstraint("ck_processing_jobs_attempt", "attempt >= 0");
            table.HasCheckConstraint(
                "ck_processing_jobs_awaiting_reason",
                $"(state = '{WireNames<JobState>.Of(JobState.AwaitingUser)}') = (awaiting_reason IS NOT NULL)");

            table.HasCheckConstraint(
                "ck_processing_jobs_failure",
                $"(state = '{WireNames<JobState>.Of(JobState.FailedPermanent)}') = (failure IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_processing_jobs_failure_name",
                $"failure IS NULL OR failure IN ({WireNames<JobFailure>.AsSqlList()})");
        });

        builder.HasKey(entity => entity.Id);
        builder.HasIndex(entity => new { entity.Kind, entity.IdempotencyKey }).IsUnique();
        builder.HasIndex(entity => new { entity.State, entity.NextAttemptAt });
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
