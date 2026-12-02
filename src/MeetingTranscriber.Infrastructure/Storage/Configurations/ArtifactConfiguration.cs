using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Meetings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class ArtifactConfiguration : IEntityTypeConfiguration<Artifact>
{
    public void Configure(EntityTypeBuilder<Artifact> builder)
    {
        builder.ToTable("artifacts", table =>
        {
            table.HasCheckConstraint("ck_artifacts_sha256", "length(sha256) = 64");
            table.HasCheckConstraint("ck_artifacts_byte_size", "byte_size >= 0");
            // The source/derived line the backup and deletion policy hangs off; moving a kind across
            // it has to be a migration.
            table.HasCheckConstraint("ck_artifacts_origin", SourceLine());
        });

        builder.HasKey(entity => entity.Id);
        builder.HasIndex(entity => new { entity.MeetingId, entity.RelativePath }).IsUnique();
        builder.HasIndex(entity => entity.Sha256);
        builder.HasIndex(entity => entity.Origin);
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
    }

    private static string SourceLine()
    {
        var sources = Quote(ArtifactOrigin.Source);
        var derived = Quote(ArtifactOrigin.Derived);
        return $"(origin = 'source' AND kind IN ({sources})) OR (origin = 'derived' AND kind IN ({derived}))";

        static string Quote(ArtifactOrigin origin) => string.Join(
            ", ",
            Enum.GetValues<ArtifactKind>()
                .Where(kind => kind.OriginOf() == origin)
                .Select(kind => $"'{WireNames<ArtifactKind>.Of(kind)}'")
                .Order(StringComparer.Ordinal));
    }
}
