using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Testing;

public static class DeepgramFixtures
{
    public const string TwoChannelLong = "two-channel-long";

    public const string TwoChannelShort = "two-channel-short";

    public const string TwoChannelOneVoiceMe = "two-channel-one-voice-me";

    public const string SingleTrackDiarized = "single-track-diarized";

    public const string TwoChannelSilentMe = "two-channel-silent-me";

    private static readonly Fixture[] Inventory =
    [
        new(TwoChannelLong, SourceProfile.Multichannel, BothSidesHeard: true),
        new(TwoChannelShort, SourceProfile.Multichannel, BothSidesHeard: true),
        new(TwoChannelOneVoiceMe, SourceProfile.Multichannel, BothSidesHeard: true),
        new(SingleTrackDiarized, SourceProfile.Diarize, BothSidesHeard: false),
        new(TwoChannelSilentMe, SourceProfile.Multichannel, BothSidesHeard: false),
    ];

    public static IReadOnlyList<string> All => [.. Inventory.Select(fixture => fixture.Name)];

    public static IReadOnlyList<string> WithBothSidesHeard =>
        [.. Inventory.Where(fixture => fixture.BothSidesHeard).Select(fixture => fixture.Name)];

    public static DirectoryInfo Directory { get; } =
        new(Path.Combine(RepositoryTree.Tests.FullName, "fixtures", "deepgram"));

    public static IReadOnlyList<string> WithProfile(SourceProfile profile) =>
        [.. Inventory.Where(fixture => fixture.Profile == profile).Select(fixture => fixture.Name)];

    public static SourceProfile ProfileOf(string name) => Entry(name).Profile;

    public static string PathOf(string name) => Path.Combine(Directory.FullName, name + ".json");

    public static IReadOnlySet<string> Vocabulary() => File
        .ReadAllLines(Path.Combine(Directory.FullName, "vocabulary.txt"))
        .Select(line => line.Trim())
        .Where(line => line.Length > 0 && !line.StartsWith('#'))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static Fixture Entry(string name) =>
        Inventory.SingleOrDefault(fixture => fixture.Name == name)
        ?? throw new ArgumentOutOfRangeException(nameof(name), name, "Not a fixture.");

    private sealed record Fixture(string Name, SourceProfile Profile, bool BothSidesHeard);
}
