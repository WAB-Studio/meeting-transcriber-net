using MeetingTranscriber.Audio.Devices;

namespace MeetingTranscriber.Audio.Tests;

public class EndpointKindTests
{
    public static TheoryData<int, EndpointKind> FormFactors() => new()
    {
        { 0, EndpointKind.SomethingElse },
        { 1, EndpointKind.Speakers },
        { 2, EndpointKind.SomethingElse },
        { 3, EndpointKind.Headphones },
        { 4, EndpointKind.SomethingElse },
        { 5, EndpointKind.Headset },
        { 6, EndpointKind.SomethingElse },
        { 7, EndpointKind.SomethingElse },
        { 8, EndpointKind.SomethingElse },
        { 9, EndpointKind.SomethingElse },
        { 10, EndpointKind.Unsaid },
    };

    public static TheoryData<int> NumbersWindowsNeverNamed() => [-1, 11, 255, int.MaxValue, int.MinValue];

    [Theory]
    [MemberData(nameof(FormFactors))]
    public void Every_form_factor_windows_names_is_one_of_the_kinds(int formFactor, EndpointKind kind) =>
        EndpointKinds.Of(formFactor).ShouldBe(kind);

    [Theory]
    [MemberData(nameof(NumbersWindowsNeverNamed))]
    public void A_number_windows_never_named_is_nothing_having_been_said(int formFactor) =>
        EndpointKinds.Of(formFactor).ShouldBe(EndpointKind.Unsaid);

    [Fact]
    public void A_device_nobody_asked_about_has_not_said_what_it_is()
    {
        var device = new AudioDevice("{an-endpoint}", "An endpoint", IsDefault: true);

        device.Kind.ShouldBe(EndpointKind.Unsaid);
    }

    [Fact]
    public void A_device_nobody_asked_about_is_a_different_answer_from_the_same_endpoint_enumerated()
    {
        var unasked = new AudioDevice("{an-endpoint}", "An endpoint", IsDefault: true);

        (unasked with { Kind = EndpointKind.Speakers }).ShouldNotBe(unasked);
    }

    [Fact]
    public void An_endpoint_is_found_by_its_id_whatever_it_was_asked_about()
    {
        var unasked = new AudioDevice("{an-endpoint}", "An endpoint", IsDefault: true);
        var enumerated = unasked with { Kind = EndpointKind.Speakers };

        AudioDevices.Choose([enumerated], unasked.Id).ShouldBe(enumerated);
    }
}
