using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Devices;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Recording.Recorder;

namespace MeetingTranscriber.App.Services;

public interface IRecordingService : IDisposable
{
    MeetingRecording? Current { get; }

    bool HasCorpus { get; }

    UtcTimestamp Now();

    IReadOnlyList<AudioDevice> Microphones();

    IReadOnlyList<AudioProcess> Running();

    DeviceChanges WatchDevices();

    IReadOnlyList<OfferedProgram> Programs();

    SourcePreview Listen(AudioDevice? microphone, RecorderSource? source);

    LastSources? LastChosen();

    void Keep(AudioDevice microphone);

    void Keep(RecorderSource source);

    string? SpokenLastTime();

    Task StartAsync(string spoken, AudioDevice microphone, AudioProcess? follow);

    Task StopAsync(IProgress<SavingWork> told);
}
