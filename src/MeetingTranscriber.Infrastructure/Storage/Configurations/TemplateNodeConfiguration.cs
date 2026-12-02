
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.Templates;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class TemplateNodeConfiguration : IEntityTypeConfiguration<TemplateNode>
{
    public void Configure(EntityTypeBuilder<TemplateNode> builder)
    {
        builder.ToTable("template_nodes", table => table.HasCheckConstraint(
            "ck_template_nodes_role",
            $"role IN ({WireNames<MeetingNodeRole>.AsSqlList()})"));

        builder.HasKey(entity => new { entity.TemplateId, entity.NodeId, entity.Role });
        builder.HasIndex(entity => entity.NodeId);
        builder.HasOne<MeetingTemplate>().WithMany().HasForeignKey(entity => entity.TemplateId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Node>().WithMany().HasForeignKey(entity => entity.NodeId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
