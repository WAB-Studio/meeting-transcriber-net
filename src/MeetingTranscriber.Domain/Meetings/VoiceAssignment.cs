namespace MeetingTranscriber.Domain.Meetings;

public sealed record VoiceAssignment(string Label, Guid PersonId, string PersonName, SpeakerAssignmentSource By);
