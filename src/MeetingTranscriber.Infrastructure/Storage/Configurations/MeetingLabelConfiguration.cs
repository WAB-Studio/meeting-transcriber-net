using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Labels;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class MeetingLabelConfiguration : IEntityTypeConfiguration<MeetingLabel>
{
    public void Configure(EntityTypeBuilder<MeetingLabel> builder)
    {
        builder.ToTable("meeting_labels");
        builder.HasKey(entity => new { entity.MeetingId, entity.LabelId });
        builder.HasIndex(entity => entity.LabelId);
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Label>().WithMany().HasForeignKey(entity => entity.LabelId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
