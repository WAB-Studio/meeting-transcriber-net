
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Meetings.Templates;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class TemplatePersonConfiguration : IEntityTypeConfiguration<TemplatePerson>
{
    public void Configure(EntityTypeBuilder<TemplatePerson> builder)
    {
        builder.ToTable("template_people", table => table.HasCheckConstraint(
            "ck_template_people_role",
            $"role IN ({WireNames<MeetingPersonRole>.AsSqlList()})"));

        builder.HasKey(entity => new { entity.TemplateId, entity.PersonId, entity.Role });
        builder.HasIndex(entity => entity.PersonId);
        builder.HasOne<MeetingTemplate>().WithMany().HasForeignKey(entity => entity.TemplateId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Person>().WithMany().HasForeignKey(entity => entity.PersonId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
