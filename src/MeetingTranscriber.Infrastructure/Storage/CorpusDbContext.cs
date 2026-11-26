using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace MeetingTranscriber.Infrastructure.Storage;

public sealed class CorpusDbContext(DbContextOptions<CorpusDbContext> options) : DbContext(options)
{
    private const string CreatedAtColumn = "created_at";

    private string? _database;

    public DirectoryInfo Root
    {
        get
        {
            var database = Path.GetFullPath(DatabaseFile());
            _database ??= database;

            if (!string.Equals(_database, database, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"This corpus was opened on '{_database}' and is now on '{database}'. A corpus "
                    + "is a database and the folder it is in, so one moved to another database is "
                    + "no longer the corpus whose folder anything holding it is writing into.");
            }

            return new DirectoryInfo(Path.GetDirectoryName(database)!);
        }
    }

    public DbSet<Meeting> Meetings => Set<Meeting>();

    public DbSet<Artifact> Artifacts => Set<Artifact>();

    public DbSet<CaptureRun> CaptureRuns => Set<CaptureRun>();

    public DbSet<CaptureSourceChange> CaptureSourceChanges => Set<CaptureSourceChange>();

    public DbSet<ProcessingJob> ProcessingJobs => Set<ProcessingJob>();

    public DbSet<TranscriptionRun> TranscriptionRuns => Set<TranscriptionRun>();

    public DbSet<ExtractionRun> ExtractionRuns => Set<ExtractionRun>();

    public DbSet<ExtractionRunRefusal> ExtractionRefusals => Set<ExtractionRunRefusal>();

    public DbSet<Utterance> Utterances => Set<Utterance>();

    public DbSet<TurnSource> TurnSources => Set<TurnSource>();

    public DbSet<Summary> Summaries => Set<Summary>();

    public DbSet<Decision> Decisions => Set<Decision>();

    public DbSet<ActionItem> ActionItems => Set<ActionItem>();

    public DbSet<OpenQuestion> OpenQuestions => Set<OpenQuestion>();

    public DbSet<ActionItemProgress> ActionItemProgress => Set<ActionItemProgress>();

    public DbSet<Node> Nodes => Set<Node>();

    public DbSet<MeetingNode> MeetingNodes => Set<MeetingNode>();

    public DbSet<MeetingTemplate> Templates => Set<MeetingTemplate>();

    public DbSet<TemplateNode> TemplateNodes => Set<TemplateNode>();

    public DbSet<TemplatePerson> TemplatePeople => Set<TemplatePerson>();

    public DbSet<Person> People => Set<Person>();

    public DbSet<Affiliation> Affiliations => Set<Affiliation>();

    public DbSet<MeetingPerson> MeetingPeople => Set<MeetingPerson>();

    public DbSet<SpeakerAssignment> SpeakerAssignments => Set<SpeakerAssignment>();

    public DbSet<TerminologyCorrection> TerminologyCorrections => Set<TerminologyCorrection>();

    public DbSet<Setting> Settings => Set<Setting>();

    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    private string DatabaseFile()
    {
        var source = Database.GetDbConnection().DataSource;

        if (!Path.IsPathFullyQualified(source) || Path.GetDirectoryName(source) is not { Length: > 0 })
        {
            throw new InvalidOperationException(
                $"This corpus is open on '{source}', which is not the full path of a file in a "
                + $"corpus folder, so there is no folder to write its artifacts into. A corpus is "
                + $"opened by naming its folder, through {nameof(CorpusDatabase)}.");
        }

        return source;
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<UtcTimestamp>().HaveConversion<UtcTimestampConverter>();
        builder.Properties<Duration>().HaveConversion<DurationConverter>();
        builder.Properties<AudioChannel>().HaveConversion<AudioChannelConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CorpusDbContext).Assembly);

        ApplyEnumNames(modelBuilder);
        ApplySnakeCaseNames(modelBuilder);
        SealCreatedAt(modelBuilder);
    }

    private static void ApplyEnumNames(ModelBuilder modelBuilder)
    {
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                if (!type.IsEnum || type == typeof(AudioChannel))
                {
                    continue;
                }

                var converter = (ValueConverter)Activator.CreateInstance(
                    typeof(EnumWireConverter<>).MakeGenericType(type))!;
                property.SetValueConverter(converter);
            }
        }
    }

    private static void SealCreatedAt(ModelBuilder modelBuilder)
    {
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                if (property.GetColumnName() == CreatedAtColumn)
                {
                    property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
                }
            }
        }
    }

    private static void ApplySnakeCaseNames(ModelBuilder modelBuilder)
    {
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                if (entity.IsOwned() && property.IsPrimaryKey())
                {
                    continue;
                }

                var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                var suffix = type == typeof(Duration) ? "_ms" : string.Empty;
                property.SetColumnName(WireNames.ToSnakeCase(property.Name) + suffix);
            }

            foreach (var index in entity.GetIndexes())
            {
                index.SetDatabaseName(index.GetDatabaseName()?.ToLowerInvariant());
            }

            foreach (var key in entity.GetKeys())
            {
                key.SetName(key.GetName()?.ToLowerInvariant());
            }

            foreach (var foreignKey in entity.GetForeignKeys())
            {
                foreignKey.SetConstraintName(foreignKey.GetConstraintName()?.ToLowerInvariant());
            }
        }
    }
}
