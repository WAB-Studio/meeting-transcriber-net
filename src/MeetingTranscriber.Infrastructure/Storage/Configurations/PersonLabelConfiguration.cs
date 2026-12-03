using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Domain.Meetings.People;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class PersonLabelConfiguration : IEntityTypeConfiguration<PersonLabel>
{
    public void Configure(EntityTypeBuilder<PersonLabel> builder)
    {
        builder.ToTable("person_labels");
        builder.HasKey(entity => new { entity.PersonId, entity.LabelId });
        builder.HasIndex(entity => entity.LabelId);
        builder.HasOne<Person>().WithMany().HasForeignKey(entity => entity.PersonId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Label>().WithMany().HasForeignKey(entity => entity.LabelId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
