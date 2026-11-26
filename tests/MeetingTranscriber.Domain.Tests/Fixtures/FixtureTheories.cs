namespace MeetingTranscriber.Domain.Tests.Fixtures;

public static class FixtureTheories
{
    public static TheoryData<string> Each => new(DeepgramFixtures.All);

    public static TheoryData<string> EachWithBothSidesHeard => new(DeepgramFixtures.WithBothSidesHeard);
}
