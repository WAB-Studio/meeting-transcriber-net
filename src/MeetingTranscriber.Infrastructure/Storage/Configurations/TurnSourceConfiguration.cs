using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class TurnSourceConfiguration : IEntityTypeConfiguration<TurnSource>
{
    public void Configure(EntityTypeBuilder<TurnSource> builder)
    {
        builder.ToTable("turn_sources");
        builder.HasKey(entity => entity.MeetingId);
        builder.HasOne<Meeting>().WithMany().HasForeignKey(entity => entity.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Artifact>().WithMany().HasForeignKey(entity => entity.ResponseArtifactId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
