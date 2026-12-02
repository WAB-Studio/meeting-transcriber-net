
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class AffiliationConfiguration : IEntityTypeConfiguration<Affiliation>
{
    public void Configure(EntityTypeBuilder<Affiliation> builder)
    {
        builder.ToTable("affiliations", table =>
        {
            table.HasCheckConstraint("ck_affiliations_organization", $"organization_kind = '{WireNames<NodeKind>.Of(NodeKind.Organization)}'");
            table.HasCheckConstraint(
                "ck_affiliations_period",
                "started_at IS NULL OR ended_at IS NULL OR ended_at >= started_at");
        });

        builder.HasKey(entity => entity.Id);
        // Somebody can leave an organization and come back, but never be at it twice at once.
        builder.HasIndex(entity => new { entity.PersonId, entity.OrganizationId })
            .IsUnique()
            .HasFilter("ended_at IS NULL");
        builder.HasOne<Person>().WithMany().HasForeignKey(entity => entity.PersonId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Node>().WithMany()
            .HasForeignKey(entity => new { entity.OrganizationId, entity.OrganizationKind })
            .HasPrincipalKey(node => new { node.Id, node.Kind })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
