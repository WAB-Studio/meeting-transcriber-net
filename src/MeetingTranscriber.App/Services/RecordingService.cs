using MeetingTranscriber.Recording.Recorder;
using MeetingTranscriber.Audio;
using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Devices;
using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Recording;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.App.Services;

public sealed class RecordingService(AppSession session, SourceChoiceStore kept, TimeProvider clock) : IDisposable
{
    private CorpusDbContext? _context;

    public MeetingRecording? Current { get; private set; }

    public bool HasCorpus => session.Corpus?.Folder is not null;

    public UtcTimestamp Now() => UtcTimestamp.From(clock.GetUtcNow());

    public IReadOnlyList<AudioDevice> Microphones() => AudioDevices.Microphones();

    public IReadOnlyList<AudioProcess> Running() => AudioProcesses.Running();

    public DeviceChanges WatchDevices() => DeviceChanges.Register();

    public IReadOnlyList<OfferedProgram> Programs() =>
    [
        .. AudioPrograms.List()
            .OrderBy(program => program.Process.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(program => program.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(program => program.Process.Id),
    ];

    public SourcePreview Listen(AudioDevice? microphone, RecorderSource? source) =>
        SourcePreview.Open(microphone, source);

    public LastSources? LastChosen() => kept.Read();

    public void Keep(AudioDevice microphone) => kept.KeepMicrophone(microphone);

    public void Keep(RecorderSource source) => kept.KeepSource(source);

    public string? SpokenLastTime()
    {
        if (session.Corpus?.Folder is not { } folder || !CorpusDatabase.HoldsACorpus(folder))
        {
            return null;
        }

        using var context = CorpusDatabase.Open(folder);
        return context.Meetings
            .AsNoTracking()
            .Where(meeting => context.Artifacts.Any(
                artifact => artifact.MeetingId == meeting.Id && artifact.Kind == ArtifactKind.Audio))
            .OrderByDescending(meeting => meeting.StartedAt)
            .Select(meeting => meeting.Language)
            .FirstOrDefault();
    }

    public async Task StartAsync(string spoken, AudioDevice microphone, AudioProcess? follow)
    {
        var folder = session.Corpus?.Folder ?? throw new InvalidOperationException("There is no corpus to record into.");

        (_context, Current) = await Task.Run(() =>
        {
            folder.Create();
            var context = CorpusDatabase.OpenMigrated(folder);

            try
            {
                return (context, MeetingRecording.Start(context, spoken, microphone, follow, Now()));
            }
            catch
            {
                context.Dispose();
                throw;
            }
        });
    }

    public async Task StopAsync(IProgress<SavingWork> told)
    {
        if (Current is not { } recording || _context is not { } context)
        {
            return;
        }

        try
        {
            await Task.Run(() =>
            {
                try
                {
                    recording.Stop(Now(), told);
                }
                finally
                {
                    context.Dispose();
                }
            });
        }
        catch
        {
            recording.Dispose();
            throw;
        }
        finally
        {
            Current = null;
            _context = null;
        }
    }

    public void Dispose()
    {
        Current?.Dispose();
        _context?.Dispose();
        Current = null;
        _context = null;
    }
}
