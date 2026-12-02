namespace MeetingTranscriber.Domain.Audio;

public static class CaptureModeExtensions
{
    public static string ToWireName(this CaptureMode mode) =>
        mode is CaptureMode.OneProgram ? "one_program" : "whole_machine";

    public static CaptureMode FromWireName(string name) => name switch
    {
        "one_program" => CaptureMode.OneProgram,
        "whole_machine" => CaptureMode.WholeMachine,
        _ => throw new AudioContractException($"Unknown capture mode '{name}'."),
    };
}
