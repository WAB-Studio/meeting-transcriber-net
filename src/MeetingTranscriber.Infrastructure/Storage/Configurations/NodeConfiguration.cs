
using MeetingTranscriber.Domain.Meetings.Classification;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class NodeConfiguration : IEntityTypeConfiguration<Node>
{
    public void Configure(EntityTypeBuilder<Node> builder)
    {
        builder.ToTable("nodes", table =>
        {
            table.HasCheckConstraint("ck_nodes_kind", $"kind IN ({WireNames<NodeKind>.AsSqlList()})");
            table.HasCheckConstraint("ck_nodes_depth", $"depth BETWEEN 0 AND {Node.MaxDepth}");
            table.HasCheckConstraint("ck_nodes_root", "(parent_id IS NULL) = (depth = 0)");
            table.HasCheckConstraint(
                "ck_nodes_parent",
                "(parent_id IS NULL) = (parent_kind IS NULL) AND (parent_id IS NULL) = (parent_depth IS NULL)");
            table.HasCheckConstraint(
                "ck_nodes_child_depth",
                "parent_depth IS NULL OR depth = parent_depth + 1");
            table.HasCheckConstraint("ck_nodes_parent_kind", ClassOrder());
        });

        builder.HasKey(entity => entity.Id);
        builder.HasAlternateKey(entity => new { entity.Id, entity.Kind });
        builder.HasAlternateKey(entity => new { entity.Id, entity.Kind, entity.Depth });
        builder.HasIndex(entity => new { entity.ParentId, entity.Name }).IsUnique();
        // SQLite counts NULLs as distinct, so the index above would let two roots share a name.
        builder.HasIndex(entity => entity.Name).IsUnique().HasFilter("parent_id IS NULL");
        builder.HasOne<Node>().WithMany()
            .HasForeignKey(entity => new { entity.ParentId, entity.ParentKind, entity.ParentDepth })
            .HasPrincipalKey(parent => new { parent.Id, parent.Kind, parent.Depth })
            .OnDelete(DeleteBehavior.Cascade);
    }

    private static string ClassOrder()
    {
        var kinds = Enum.GetValues<NodeKind>().Order().ToArray();

        var roots = kinds.Where(Node.CanBeRoot).Select(Quoted);
        var under = kinds
            .Where(parent => Node.Holds(parent) is not null)
            .Select(parent => $"(parent_kind IS {Quoted(parent)} AND kind = {Quoted(Node.Holds(parent)!.Value)})");

        return $"(parent_kind IS NULL AND kind IN ({string.Join(", ", roots)})) OR {string.Join(" OR ", under)}";

        static string Quoted(NodeKind kind) => $"'{WireNames<NodeKind>.Of(kind)}'";
    }
}
