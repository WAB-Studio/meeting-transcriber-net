using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.Terminology;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed class TerminologyRepository(CorpusDbContext context, TimeProvider clock)
{
    private UtcTimestamp Now => UtcTimestamp.From(clock.GetUtcNow());

    public TerminologyCorrection Correct(
        string wrongText,
        string correctText,
        TerminologyMatchMode matchMode = TerminologyMatchMode.Exact,
        Node? under = null,
        Guid? meetingId = null)
    {
        var correction = new TerminologyCorrection
        {
            Id = Guid.NewGuid(),
            NodeId = under?.Id,
            MeetingId = meetingId,
            WrongText = wrongText,
            CorrectText = correctText,
            MatchMode = matchMode,
            CreatedAt = Now,
        };

        context.TerminologyCorrections.Add(correction);
        context.SaveChanges();
        return correction;
    }

    public void Drop(TerminologyCorrection correction)
    {
        context.TerminologyCorrections.Remove(correction);
        context.SaveChanges();
    }
}
