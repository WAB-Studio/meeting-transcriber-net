using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Nodex;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class NodexNoteConfiguration : IEntityTypeConfiguration<NodexNote>
{
    public void Configure(EntityTypeBuilder<NodexNote> builder)
    {
        builder.ToTable("nodex_notes", table => table.HasCheckConstraint("ck_nodex_notes_tries", "tries >= 0"));
        builder.HasKey(entity => entity.MeetingId);
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
