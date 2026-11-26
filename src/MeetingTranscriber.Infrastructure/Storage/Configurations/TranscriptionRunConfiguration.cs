using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class TranscriptionRunConfiguration : IEntityTypeConfiguration<TranscriptionRun>
{
    public void Configure(EntityTypeBuilder<TranscriptionRun> builder)
    {
        builder.ToTable("transcription_runs", table =>
        {
            table.HasCheckConstraint(
                "ck_transcription_runs_source_profile",
                $"source_profile IN ({WireNames<SourceProfile>.AsSqlList()})");
            table.HasCheckConstraint("ck_transcription_runs_audio_sha256", "length(audio_sha256) = 64");
            table.HasCheckConstraint(
                "ck_transcription_runs_cost",
                "estimated_cost_micros IS NULL OR estimated_cost_micros >= 0");
        });

        builder.HasKey(entity => entity.Id);
        builder.HasIndex(entity => new { entity.AudioSha256, entity.BillableConfigHash });
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasProcessingJob();
        builder.HasOne<Artifact>().WithMany().HasForeignKey(entity => entity.ResponseArtifactId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
