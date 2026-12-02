using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class OpenQuestionConfiguration : IEntityTypeConfiguration<OpenQuestion>
{
    public void Configure(EntityTypeBuilder<OpenQuestion> builder)
    {
        builder.ToTable("open_questions", table =>
        {
            table.HasOrdinalCheck();
            table.HasCheckConstraint("ck_open_questions_evidence_span", "start_ms >= 0 AND end_ms >= start_ms");
        });

        builder.HasKey(entity => entity.Id);
        builder.HasIndex(entity => entity.MeetingId);
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasExtractionPosition();
        builder.OwnsOne(entity => entity.Evidence).ReferencesUtterance();
    }
}
