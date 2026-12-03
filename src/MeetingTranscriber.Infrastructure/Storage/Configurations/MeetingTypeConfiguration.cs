using MeetingTranscriber.Domain.Meetings.Labels;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class MeetingTypeConfiguration : IEntityTypeConfiguration<MeetingType>
{
    public void Configure(EntityTypeBuilder<MeetingType> builder)
    {
        builder.ToTable("meeting_types");
        builder.HasKey(entity => entity.Id);
        builder.Property(entity => entity.Name).UseCollation("NOCASE");
        builder.HasIndex(entity => entity.Name).IsUnique();
    }
}
