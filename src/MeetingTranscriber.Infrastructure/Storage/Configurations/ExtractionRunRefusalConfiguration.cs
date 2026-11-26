using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Knowledge;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingTranscriber.Infrastructure.Storage.Configurations;

internal sealed class ExtractionRunRefusalConfiguration : IEntityTypeConfiguration<ExtractionRunRefusal>
{
    public void Configure(EntityTypeBuilder<ExtractionRunRefusal> builder)
    {
        builder.ToTable("extraction_refusals", table =>
        {
            table.HasCheckConstraint("ck_extraction_refusals_ordinal", "ordinal >= 0");
            table.HasCheckConstraint(
                "ck_extraction_refusals_condition",
                $"condition IN ({WireNames<ExtractionCondition>.AsSqlList()})");
        });

        builder.HasKey(entity => new { entity.ExtractionRunId, entity.Ordinal });
        builder.HasOne<ExtractionRun>().WithMany().HasForeignKey(entity => entity.ExtractionRunId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
