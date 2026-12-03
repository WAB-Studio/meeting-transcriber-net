using MeetingTranscriber.Domain.Meetings.Labels;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class LabelConfiguration : IEntityTypeConfiguration<Label>
{
    public void Configure(EntityTypeBuilder<Label> builder)
    {
        builder.ToTable("labels");
        builder.HasKey(entity => entity.Id);
        builder.HasIndex(entity => new { entity.ParentId, entity.Name }).IsUnique();
        // SQLite counts NULLs as distinct, so the index above would let two roots share a name.
        builder.HasIndex(entity => entity.Name).IsUnique().HasFilter("parent_id IS NULL");
        builder.HasOne<Label>().WithMany().HasForeignKey(entity => entity.ParentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
