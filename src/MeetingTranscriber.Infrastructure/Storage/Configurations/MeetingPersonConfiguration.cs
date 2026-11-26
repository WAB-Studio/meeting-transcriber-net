using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class MeetingPersonConfiguration : IEntityTypeConfiguration<MeetingPerson>
{
    public void Configure(EntityTypeBuilder<MeetingPerson> builder)
    {
        builder.ToTable("meeting_people", table => table.HasCheckConstraint(
            "ck_meeting_people_role",
            $"role IN ({WireNames<MeetingPersonRole>.AsSqlList()})"));

        builder.HasKey(entity => new { entity.MeetingId, entity.PersonId, entity.Role });
        builder.HasIndex(entity => entity.PersonId);
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Person>().WithMany().HasForeignKey(entity => entity.PersonId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
