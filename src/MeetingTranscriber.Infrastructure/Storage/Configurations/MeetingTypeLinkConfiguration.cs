using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Labels;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class MeetingTypeLinkConfiguration : IEntityTypeConfiguration<MeetingTypeLink>
{
    public void Configure(EntityTypeBuilder<MeetingTypeLink> builder)
    {
        builder.ToTable("meeting_type_links");
        builder.HasKey(entity => new { entity.MeetingId, entity.MeetingTypeId });
        builder.HasIndex(entity => entity.MeetingTypeId);
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<MeetingType>().WithMany().HasForeignKey(entity => entity.MeetingTypeId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
