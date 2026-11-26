using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Meetings.Voices;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class SpeakerAssignmentConfiguration : IEntityTypeConfiguration<SpeakerAssignment>
{
    public void Configure(EntityTypeBuilder<SpeakerAssignment> builder)
    {
        builder.ToTable("speaker_assignments");
        builder.HasKey(entity => new { entity.MeetingId, entity.SpeakerLabel });
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Person>().WithMany().HasForeignKey(entity => entity.PersonId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
