using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class CaptureRunConfiguration : IEntityTypeConfiguration<CaptureRun>
{
    public void Configure(EntityTypeBuilder<CaptureRun> builder)
    {
        builder.ToTable("capture_runs", table =>
        {
            table.HasCheckConstraint(
                "ck_capture_runs_others_capture_mode",
                $"others_capture_mode IN ({WireNames<CaptureMode>.AsSqlList()})");

            table.HasCheckConstraint(
                "ck_capture_runs_others_process",
                $"(others_capture_mode = '{CaptureMode.OneProgram.ToWireName()}')"
                + " = (others_process IS NOT NULL)");
        });
        builder.HasKey(entity => entity.Id);
        builder.HasIndex(entity => new { entity.MeetingId, entity.StartedAt });
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
