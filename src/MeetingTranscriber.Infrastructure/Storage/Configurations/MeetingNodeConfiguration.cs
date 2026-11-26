using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Classification;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class MeetingNodeConfiguration : IEntityTypeConfiguration<MeetingNode>
{
    public void Configure(EntityTypeBuilder<MeetingNode> builder)
    {
        builder.ToTable("meeting_nodes", table => table.HasCheckConstraint(
            "ck_meeting_nodes_role",
            $"role IN ({WireNames<MeetingNodeRole>.AsSqlList()})"));

        builder.HasKey(entity => new { entity.MeetingId, entity.NodeId, entity.Role });
        builder.HasIndex(entity => entity.NodeId);
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Node>().WithMany().HasForeignKey(entity => entity.NodeId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
