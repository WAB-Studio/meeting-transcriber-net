using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Domain.Meetings.Terminology;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class TerminologyCorrectionConfiguration : IEntityTypeConfiguration<TerminologyCorrection>
{
    public void Configure(EntityTypeBuilder<TerminologyCorrection> builder)
    {
        builder.ToTable("terminology_corrections", table => table.HasCheckConstraint(
            "ck_terminology_corrections_scope",
            "label_id IS NULL OR meeting_id IS NULL"));
        builder.HasKey(entity => entity.Id);
        builder.HasOne<Label>().WithMany().HasForeignKey(entity => entity.LabelId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
