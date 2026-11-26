namespace MeetingTranscriber.Domain.Meetings.Voices;

public sealed record VoiceAssignment(string Label, Guid PersonId, string PersonName, SpeakerAssignmentSource By);
