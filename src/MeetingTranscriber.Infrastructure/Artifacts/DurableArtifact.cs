using System.Security.Cryptography;
using System.Text;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Artifacts;

public sealed class ArtifactWriteException(string message) : Exception(message);

public static class DurableArtifact
{
    public static Artifact Write(
        CorpusDbContext context,
        Guid meetingId,
        ArtifactKind kind,
        string relativePath,
        UtcTimestamp now,
        Action<Stream> contents)
    {
        using var staged = StagedArtifact.Stage(context, meetingId, kind, relativePath, contents);
        return staged.Commit(now);
    }

    public static Artifact Adopt(
        CorpusDbContext context,
        Guid meetingId,
        ArtifactKind kind,
        string relativePath,
        long byteSize,
        string sha256,
        UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256);
        CorpusFiles.EnsureBelongsTo(meetingId, relativePath);

        if (kind.MayBeReplaced())
        {
            throw new ArtifactWriteException(
                $"A {kind} may not be adopted. This method's whole safety argument is that the "
                + "caller has just produced the bytes it is claiming from something that makes the "
                + "same file every time — true of a kind never rewritten, and not a reason to trust "
                + "a file blind for a kind the corpus can freely replace.");
        }

        if (context.Artifacts.Any(row => row.MeetingId == meetingId && row.RelativePath == relativePath))
        {
            throw new ArtifactWriteException(
                $"'{relativePath}' already has a row. Adopting is for a file the corpus has never "
                + "heard of, and this one is not that.");
        }

        var file = CorpusFiles.Locate(context.Root, relativePath);
        file.Refresh();
        if (!file.Exists)
        {
            throw new ArtifactWriteException(
                $"'{relativePath}' is not on disk, so there is nothing at that path to adopt.");
        }

        var artifact = new Artifact
        {
            Id = Guid.NewGuid(),
            MeetingId = meetingId,
            Kind = kind,
            Origin = kind.OriginOf(),
            RelativePath = relativePath,
            ByteSize = byteSize,
            Sha256 = sha256,
            ConfirmedAt = now,
        };
        context.Artifacts.Add(artifact);

        return artifact;
    }

    public static Artifact WriteText(
        CorpusDbContext context,
        Guid meetingId,
        ArtifactKind kind,
        string relativePath,
        UtcTimestamp now,
        string text) =>
        Write(context, meetingId, kind, relativePath, now, Utf8(text));

    public static IReadOnlyList<Artifact> WriteAllText(
        CorpusDbContext context,
        Guid meetingId,
        UtcTimestamp now,
        params (ArtifactKind Kind, string RelativePath, string Text)[] files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var staged = new List<StagedArtifact>(files.Length);
        try
        {
            foreach (var (kind, relativePath, text) in files)
            {
                staged.Add(StagedArtifact.Stage(context, meetingId, kind, relativePath, Utf8(text)));
            }

            return StagedArtifact.CommitAll(now, [.. staged]);
        }
        finally
        {
            foreach (var pending in staged)
            {
                pending.Dispose();
            }
        }
    }

    private static Action<Stream> Utf8(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return stream =>
        {
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
            writer.Write(text);
        };
    }
}

public sealed class StagedArtifact : IDisposable
{
    private readonly CorpusDbContext _corpus;
    private readonly Guid _meetingId;
    private FileInfo? _temporary;
    private FileStream? _held;

    private StagedArtifact(
        CorpusDbContext corpus,
        Guid meetingId,
        ArtifactKind kind,
        string relativePath,
        FileInfo temporary,
        FileStream held,
        long byteSize,
        string sha256)
    {
        _corpus = corpus;
        _meetingId = meetingId;
        _temporary = temporary;
        _held = held;
        Kind = kind;
        RelativePath = relativePath;
        ByteSize = byteSize;
        Sha256 = sha256;
    }

    public ArtifactKind Kind { get; }

    public string RelativePath { get; }

    public long ByteSize { get; }

    public string Sha256 { get; }

    public bool IsPending => _temporary is not null;

    public static StagedArtifact Stage(
        CorpusDbContext corpus,
        Guid meetingId,
        ArtifactKind kind,
        string relativePath,
        Action<Stream> contents)
    {
        ArgumentNullException.ThrowIfNull(corpus);
        ArgumentNullException.ThrowIfNull(contents);
        CorpusFiles.EnsureBelongsTo(meetingId, relativePath);

        var destination = CorpusFiles.Locate(corpus.Root, relativePath);
        destination.Directory!.Create();

        var temporary = CorpusFiles.UnfinishedBeside(destination);
        FileStream? held = null;

        try
        {
            held = new FileStream(
                temporary.FullName, FileMode.CreateNew, FileAccess.Write, FileShare.Read);

            string intended;
            using (var hashing = new HashingStream(held))
            {
                contents(hashing);
                hashing.Flush();
                intended = hashing.Hex();
            }

            held.Flush(flushToDisk: true);

            temporary.Refresh();
            string written;
            using (var readBack = new FileStream(
                temporary.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                written = CorpusFiles.Sha256Of(readBack);
            }

            if (!string.Equals(written, intended, StringComparison.Ordinal))
            {
                throw new ArtifactWriteException(
                    $"'{relativePath}' read back as {written} after being written as {intended}. "
                    + "The disk did not keep what it was given, and nothing was put in place.");
            }

            return new StagedArtifact(
                corpus, meetingId, kind, relativePath, temporary, held, temporary.Length, written);
        }
        catch
        {
            held?.Dispose();
            Delete(temporary);
            throw;
        }
    }

    public Artifact Commit(UtcTimestamp now) => CommitAll(now, this)[0];

    internal static IReadOnlyList<Artifact> CommitAll(UtcTimestamp now, params StagedArtifact[] staged)
    {
        ArgumentNullException.ThrowIfNull(staged);

        if (staged.Length is 0)
        {
            return [];
        }

        RefuseTwoOfOnePath(staged);

        var recorded = new Artifact?[staged.Length];
        for (var i = 0; i < staged.Length; i++)
        {
            recorded[i] = staged[i].Refusals();
        }

        var superseded = staged.Length > 1 ? VacateAll(staged) : [];

        foreach (var one in staged)
        {
            one.Move();
        }

        foreach (var old in superseded)
        {
            Delete(old);
        }

        var artifacts = new Artifact[staged.Length];
        for (var i = 0; i < staged.Length; i++)
        {
            artifacts[i] = staged[i].Record(recorded[i], now);
        }

        staged[0]._corpus.SaveChanges();
        return artifacts;
    }

    private static void RefuseTwoOfOnePath(StagedArtifact[] staged)
    {
        var named = new HashSet<string>(CorpusFiles.PathComparer);
        foreach (var one in staged)
        {
            if (!named.Add(one.RelativePath))
            {
                throw new ArtifactWriteException(
                    $"'{one.RelativePath}' names a destination this set already holds. A path holds "
                    + "one artifact, so the second write would replace the first and leave the "
                    + "corpus with two rows for one file.");
            }
        }
    }

    private static IReadOnlyList<FileInfo> VacateAll(StagedArtifact[] staged)
    {
        var emptied = new List<(FileInfo Aside, FileInfo Destination)>(staged.Length);

        try
        {
            foreach (var one in staged)
            {
                if (one.Vacate() is { } moved)
                {
                    emptied.Add(moved);
                }
            }
        }
        catch
        {
            for (var i = emptied.Count - 1; i >= 0; i--)
            {
                PutBack(emptied[i]);
            }

            throw;
        }

        return [.. emptied.Select(moved => moved.Aside)];
    }

    private (FileInfo Aside, FileInfo Destination)? Vacate()
    {
        if (!Kind.MayBeReplaced())
        {
            return null;
        }

        var destination = CorpusFiles.Locate(_corpus.Root, RelativePath);
        if (!StillThere(destination))
        {
            return null;
        }

        var aside = CorpusFiles.SupersededBeside(destination);
        File.Move(destination.FullName, aside.FullName);
        return (aside, destination);
    }

    private static void PutBack((FileInfo Aside, FileInfo Destination) moved)
    {
        try
        {
            File.Move(moved.Aside.FullName, moved.Destination.FullName);
        }
        catch (Exception unrecoverable) when (unrecoverable is IOException or UnauthorizedAccessException)
        {
        }
    }

    private Artifact? Refusals()
    {
        if (_temporary is null)
        {
            throw new InvalidOperationException($"'{RelativePath}' has already been put in place.");
        }

        var artifact = _corpus.Artifacts.FirstOrDefault(
            row => row.MeetingId == _meetingId && row.RelativePath == RelativePath);

        if (artifact is not null && artifact.Kind != Kind)
        {
            throw new ArtifactWriteException(
                $"'{RelativePath}' is this meeting's {artifact.Kind} and this write calls it a "
                + $"{Kind}. A path holds one kind for as long as the corpus does, so this is a "
                + "caller naming the wrong file rather than an artifact changing what it is.");
        }

        if (!Kind.MayBeReplaced() && StillThere(CorpusFiles.Locate(_corpus.Root, RelativePath)))
        {
            throw AlreadyThere();
        }

        if (!Kind.MayBeReplaced()
            && artifact is not null
            && !string.Equals(artifact.Sha256, Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw AlreadyRecorded(artifact);
        }

        return artifact;
    }

    private void Move()
    {
        var temporary = _temporary!;
        var destination = CorpusFiles.Locate(_corpus.Root, RelativePath);
        var replaceable = Kind.MayBeReplaced();

        _held?.Dispose();
        _held = null;

        try
        {
            File.Move(temporary.FullName, destination.FullName, overwrite: replaceable);
        }
        catch (IOException) when (!replaceable && StillThere(destination))
        {
            throw AlreadyThere();
        }

        _temporary = null;
    }

    private Artifact Record(Artifact? artifact, UtcTimestamp now)
    {
        if (artifact is null)
        {
            artifact = new Artifact
            {
                Id = Guid.NewGuid(),
                MeetingId = _meetingId,
                Kind = Kind,
                Origin = Kind.OriginOf(),
                RelativePath = RelativePath,
                ByteSize = ByteSize,
                Sha256 = Sha256,
                ConfirmedAt = now,
            };
            _corpus.Artifacts.Add(artifact);
        }
        else
        {
            artifact.ByteSize = ByteSize;
            artifact.Sha256 = Sha256;

            artifact.ConfirmedAt = now;
        }

        return artifact;
    }

    private ArtifactWriteException AlreadyThere() =>
        new($"'{RelativePath}' is already there and a {Kind} is never rewritten. Writing it "
            + "again would destroy the only copy of something that cannot be obtained a "
            + "second time.");

    private ArtifactWriteException AlreadyRecorded(Artifact artifact) =>
        new($"'{RelativePath}' is this meeting's {Kind} and this corpus already records different "
            + $"bytes there - {artifact.Sha256[..12]}… and not {Sha256[..12]}…. A {Kind} is never "
            + "rewritten, and the file having gone missing does not make these the bytes that were "
            + "paid for. Put the original back with `restore`, or file this one onto a meeting of "
            + "its own.");

    public void Dispose()
    {
        _held?.Dispose();
        _held = null;

        if (_temporary is { } temporary)
        {
            _temporary = null;
            Delete(temporary);
        }
    }

    private static bool StillThere(FileInfo file)
    {
        file.Refresh();
        return file.Exists;
    }

    private static void Delete(FileInfo file)
    {
        try
        {
            file.Refresh();
            if (file.Exists)
            {
                file.IsReadOnly = false;
                File.Delete(file.FullName);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed class HashingStream(Stream inner) : Stream
    {
        private readonly IncrementalHash _digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => throw new NotSupportedException();
        }

        public string Hex() => Convert.ToHexStringLower(_digest.GetCurrentHash());

        public override void Write(byte[] buffer, int offset, int count) =>
            Write(new ReadOnlySpan<byte>(buffer, offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            inner.Write(buffer);
            _digest.AppendData(buffer);
        }

        public override void WriteByte(byte value) => Write([value]);

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _digest.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
