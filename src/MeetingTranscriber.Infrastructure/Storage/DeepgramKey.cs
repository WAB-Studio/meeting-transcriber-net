using System.ComponentModel;
using System.Runtime.Versioning;

using Meziantou.Framework.Win32;

namespace MeetingTranscriber.Infrastructure.Storage;

public sealed class DeepgramKeyException : Exception
{
    public DeepgramKeyException(DeepgramKeyRefusal refusal, string message)
        : base(message)
    {
        Refusal = refusal;
    }

    public DeepgramKeyException(DeepgramKeyRefusal refusal, string message, Exception cause)
        : base(message, cause)
    {
        Refusal = refusal;
    }

    public DeepgramKeyRefusal Refusal { get; }
}

public enum DeepgramKeyRefusal
{
    NoKey,

    NothingInIt,

    NotKept,

    StoreDidNotAnswer,
}

[SupportedOSPlatform("windows10.0.22000.0")]
public sealed class DeepgramKey
{
    private const string ThisInstall = "MeetingTranscriber:deepgram";

    private const string ItsUserName = "api-key";

    public DeepgramKey(string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        Target = target;
    }

    public string Target { get; }

    public bool IsThere => StoredKey() is not null;

    public static DeepgramKey OfThisInstall() => new(ThisInstall);

    public void Keep(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var secret = key.Trim();
        if (secret.Length == 0)
        {
            throw new DeepgramKeyException(
                DeepgramKeyRefusal.NothingInIt,
                "That is not a Deepgram key — there is nothing in it. Whatever key this machine "
                + "already held is still there.");
        }

        try
        {
            CredentialManager.WriteCredential(
                Target, ItsUserName, secret, CredentialPersistence.LocalMachine);
        }
        catch (Exception refused) when (refused is ArgumentOutOfRangeException or Win32Exception)
        {
            throw new DeepgramKeyException(
                DeepgramKeyRefusal.NotKept,
                "This machine would not store the Deepgram key. A key far longer than one Deepgram "
                + "issues, and a vault a policy on this machine has closed, are the two reasons it "
                + "says no.",
                refused);
        }

        string? cameBack;
        try
        {
            cameBack = Stored();
        }
        catch (DeepgramKeyException unread) when (unread.Refusal is DeepgramKeyRefusal.StoreDidNotAnswer)
        {
            throw new DeepgramKeyException(
                DeepgramKeyRefusal.NotKept,
                $"The Deepgram key was written to '{Target}' and could not be read back, so nothing "
                + "on this machine can be relied on to hold it.",
                unread.InnerException ?? unread);
        }

        if (!string.Equals(cameBack, secret, StringComparison.Ordinal))
        {
            throw new DeepgramKeyException(
                DeepgramKeyRefusal.NotKept,
                $"The Deepgram key was written to '{Target}' and what came back is not what went "
                + "in, so nothing on this machine can be relied on to hold it. Nothing is quoted "
                + "here on purpose.");
        }
    }

    public string Read() =>
        StoredKey()
        ?? throw new DeepgramKeyException(
            DeepgramKeyRefusal.NoKey,
            "There is no Deepgram key on this machine, so nothing can be transcribed until one is "
            + "kept.");

    public void Forget()
    {
        try
        {
            CredentialManager.TryDeleteCredential(Target);
        }
        catch (Win32Exception refused)
        {
            throw new DeepgramKeyException(
                DeepgramKeyRefusal.StoreDidNotAnswer,
                $"Windows would not take away what this machine holds under '{Target}'.",
                refused);
        }
    }

    private string? StoredKey() => Stored() is { } secret && secret.Trim().Length > 0 ? secret : null;

    private string? Stored()
    {
        try
        {
            return CredentialManager.ReadCredential(Target)?.Password;
        }
        catch (Win32Exception refused)
        {
            throw new DeepgramKeyException(
                DeepgramKeyRefusal.StoreDidNotAnswer,
                $"Windows would not say what this machine holds under '{Target}'.",
                refused);
        }
    }
}
