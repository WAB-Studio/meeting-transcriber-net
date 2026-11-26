using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Domain.Tests.Audio;

public class CaptureModeTests
{
    [Theory]
    [InlineData(CaptureMode.OneProgram, "one_program")]
    [InlineData(CaptureMode.WholeMachine, "whole_machine")]
    public void Modes_round_trip_through_the_name_they_are_stored_under(CaptureMode mode, string wireName)
    {
        mode.ToWireName().ShouldBe(wireName);
        CaptureModeExtensions.FromWireName(wireName).ShouldBe(mode);
    }

    [Fact]
    public void An_unknown_stored_name_is_not_guessed_at()
    {
        Should.Throw<AudioContractException>(() => CaptureModeExtensions.FromWireName("WholeMachine"));
    }

    [Theory]
    [InlineData("process_loopback")]
    [InlineData("full_loopback")]
    public void The_names_these_two_replaced_are_refused_and_not_carried_forward(string retired)
    {
        Should.Throw<AudioContractException>(() => CaptureModeExtensions.FromWireName(retired));
    }

    [Fact]
    public void A_mode_the_domain_does_not_have_has_no_stored_name()
    {
        const CaptureMode unknown = (CaptureMode)99;

        Should.Throw<AudioContractException>(() => unknown.ToWireName());
    }
}
