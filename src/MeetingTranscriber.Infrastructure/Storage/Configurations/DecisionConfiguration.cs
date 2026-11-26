using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.People;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class DecisionConfiguration : IEntityTypeConfiguration<Decision>
{
    public void Configure(EntityTypeBuilder<Decision> builder)
    {
        builder.ToTable("decisions", table =>
        {
            table.HasOrdinalCheck();
            table.HasCheckConstraint("ck_decisions_evidence_span", "start_ms >= 0 AND end_ms >= start_ms");
        });

        builder.HasKey(entity => entity.Id);
        builder.HasIndex(entity => entity.MeetingId);
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Person>().WithMany().HasForeignKey(entity => entity.DecidedByPersonId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.HasExtractionPosition();
        builder.OwnsOne(entity => entity.Evidence).ReferencesUtterance();
    }
}
