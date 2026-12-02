using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class ExtractionRunConfiguration : IEntityTypeConfiguration<ExtractionRun>
{
    public void Configure(EntityTypeBuilder<ExtractionRun> builder)
    {
        builder.ToTable("extraction_runs", table =>
        {
            table.HasCheckConstraint("ck_extraction_runs_input_hash", "length(input_hash) = 64");
            table.HasCheckConstraint(
                "ck_extraction_runs_raw_output_hash",
                "raw_output_hash IS NULL OR length(raw_output_hash) = 64");
        });

        builder.HasKey(entity => entity.Id);
        builder.HasIndex(entity => new { entity.MeetingId, entity.CreatedAt });
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasProcessingJob();
        builder.HasOne<Artifact>().WithMany().HasForeignKey(entity => entity.OutputArtifactId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne<ExtractionRun>().WithMany().HasForeignKey(entity => entity.CorrectsRunId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(entity => entity.JobId)
            .IsUnique()
            .HasFilter("corrects_run_id IS NOT NULL")
            .HasDatabaseName("ux_extraction_runs_one_correction_per_job");
    }
}
