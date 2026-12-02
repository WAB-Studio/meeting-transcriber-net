using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class CaptureSourceChangeConfiguration : IEntityTypeConfiguration<CaptureSourceChange>
{
    public void Configure(EntityTypeBuilder<CaptureSourceChange> builder)
    {
        builder.ToTable("capture_source_changes", table =>
        {
            table.HasCheckConstraint("ck_capture_source_changes_channel", "channel IN (0, 1)");

            // Channel 0 is the loopback: no device ever feeds it, and only it has a capture mode.
            table.HasCheckConstraint(
                "ck_capture_source_changes_device",
                "channel <> 0 OR device_id IS NULL");

            table.HasCheckConstraint(
                "ck_capture_source_changes_mode",
                "(channel = 0) = (mode IS NOT NULL) AND "
                + $"(mode IS NULL OR mode IN ({WireNames<CaptureMode>.AsSqlList()}))");
        });

        builder.HasKey(entity => new { entity.MeetingId, entity.At, entity.Channel });
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
