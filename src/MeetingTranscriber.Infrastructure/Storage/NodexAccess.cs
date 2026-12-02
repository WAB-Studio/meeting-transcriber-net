using System.Runtime.Versioning;

using Meziantou.Framework.Win32;

namespace MeetingTranscriber.Infrastructure.Storage;

public sealed record NodexAccount(Uri Url, string Key);

// Where Nodex is and the key its website issued, kept in Windows' credential store like the Deepgram
// key and never in the corpus: the URL as the credential's user name, the key as its secret.
[SupportedOSPlatform("windows10.0.22000.0")]
public sealed class NodexAccess
{
    private const string Target = "MeetingTranscriber:nodex";

    public NodexAccount? Read() =>
        CredentialManager.ReadCredential(Target) is { UserName: { } url, Password: { Length: > 0 } key }
            && Uri.TryCreate(url, UriKind.Absolute, out var endpoint)
            ? new NodexAccount(endpoint, key)
            : null;

    public void Keep(NodexAccount account) =>
        CredentialManager.WriteCredential(Target, account.Url.ToString(), account.Key.Trim(), CredentialPersistence.LocalMachine);

    public void Forget() => CredentialManager.TryDeleteCredential(Target);
}
