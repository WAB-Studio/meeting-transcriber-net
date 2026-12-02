
using MeetingTranscriber.Domain.Meetings.Templates;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class MeetingTemplateConfiguration : IEntityTypeConfiguration<MeetingTemplate>
{
    public void Configure(EntityTypeBuilder<MeetingTemplate> builder)
    {
        builder.ToTable("templates");
        builder.HasKey(entity => entity.Id);
        builder.HasIndex(entity => entity.Name).IsUnique();
    }
}
