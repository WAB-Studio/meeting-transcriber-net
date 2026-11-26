using System.ComponentModel;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

using MeetingTranscriber.Infrastructure.Storage;

using Meziantou.Framework.Win32;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

[SupportedOSPlatform("windows10.0.22000.0")]
public class DeepgramKeyTests : IDisposable
{
    private const string NotAKey = "sk-not-a-real-key";

    private readonly DeepgramKey key = new(TestVault.ATargetOfItsOwn());

    public void Dispose()
    {
        key.Forget();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void A_key_kept_on_this_machine_is_the_key_that_comes_back()
    {
        key.IsThere.ShouldBeFalse();

        key.Keep(NotAKey);

        key.IsThere.ShouldBeTrue();
        key.Read().ShouldBe(NotAKey);
    }

    [Fact]
    public void A_key_is_kept_without_the_space_around_it()
    {
        key.Keep($"  {NotAKey}  ");

        key.Read().ShouldBe(NotAKey);
    }

    [Fact]
    public void A_key_that_was_forgotten_is_not_on_this_machine_any_more()
    {
        key.Keep(NotAKey);

        key.Forget();

        key.IsThere.ShouldBeFalse();
        Should.Throw<DeepgramKeyException>(() => key.Read()).Refusal.ShouldBe(DeepgramKeyRefusal.NoKey);
    }

    [Fact]
    public void Forgetting_a_key_that_was_never_there_is_not_a_failure()
    {
        Should.NotThrow(() => key.Forget());

        key.IsThere.ShouldBeFalse();
    }

    [Fact]
    public void A_key_that_is_not_a_key_is_refused_before_anything_is_written()
    {
        key.Keep(NotAKey);

        Should.Throw<DeepgramKeyException>(() => key.Keep(string.Empty))
            .Refusal.ShouldBe(DeepgramKeyRefusal.NothingInIt);
        Should.Throw<DeepgramKeyException>(() => key.Keep("   "))
            .Refusal.ShouldBe(DeepgramKeyRefusal.NothingInIt);
        Should.Throw<ArgumentNullException>(() => key.Keep(null!));

        key.Read().ShouldBe(NotAKey);
    }

    [Fact]
    public void A_key_this_machine_will_not_store_is_a_refusal_and_not_a_crash()
    {
        var refused = Should.Throw<DeepgramKeyException>(() => key.Keep(new string('k', 4000)));

        refused.Refusal.ShouldBe(DeepgramKeyRefusal.NotKept);
        refused.InnerException.ShouldNotBeNull();
        refused.Message.ShouldNotContain("kkkk");
        key.IsThere.ShouldBeFalse();
    }

    [Fact]
    public void A_credential_with_nothing_in_it_is_not_a_key()
    {
        CredentialManager.WriteCredential(
            key.Target, "api-key", "   ", CredentialPersistence.LocalMachine);

        key.IsThere.ShouldBeFalse();
        Should.Throw<DeepgramKeyException>(() => key.Read());
    }

    [Fact]
    public void The_key_this_install_keeps_lives_under_one_name() =>
        DeepgramKey.OfThisInstall().Target.ShouldBe("MeetingTranscriber:deepgram");

    [Fact]
    public void Nothing_but_the_key_itself_reaches_the_credential_store() =>
        Naming("CredentialManager")
            .ShouldBe(
                [Path.Combine("MeetingTranscriber.Infrastructure", "Storage", "DeepgramKey.cs")],
                "the Windows credential store is reached by one file, so that one file is the whole "
                + "of what has to be read to know where a Deepgram key can go. A second caller is a "
                + "second place the key can be written down, and it does not have to name "
                + "DeepgramKey to be one.");

    [Fact]
    public void Nothing_but_the_key_itself_reads_a_Deepgram_key() =>
        Naming(@"\bDeepgramKey\b(?!Exception)")
            .ShouldBe(
                [
                    Path.Combine("MeetingTranscriber.App", "KeepingThisMachinesKey.cs"),
                    Path.Combine("MeetingTranscriber.App", "TranscribingOnThisMachinesKey.cs"),
                    Path.Combine("MeetingTranscriber.Cli", "DeepgramCommands.cs"),
                    Path.Combine("MeetingTranscriber.Cli", "KeyCommands.cs"),
                    Path.Combine("MeetingTranscriber.Infrastructure", "Storage", "DeepgramKey.cs"),
                ],
                "a Deepgram key is read by the thing about to spend money with it and by nothing "
                + "else, so a file off this list naming this type is a place the key can be written down. "
                + "The answer is to add the caller here on purpose, saying what it does with the "
                + "key — DeepgramCommands and TranscribingOnThisMachinesKey are on it because they "
                + "are the two things that spend with a key, KeyCommands and "
                + "KeepingThisMachinesKey because they are the prompt and the settings screen "
                + "putting one there, and the second has no read at all — and never to widen the "
                + "rule.");

    [Fact]
    public void The_settings_screen_s_way_to_the_key_cannot_read_it()
    {
        var route = new FileInfo(
            Path.Combine(RepositoryTree.Src.FullName, "MeetingTranscriber.App", "KeepingThisMachinesKey.cs"));

        route.Exists.ShouldBeTrue();
        File.ReadAllText(route.FullName).ShouldNotContain(".Read(");
    }

    private static IReadOnlyList<string> Naming(string pattern)
    {
        var src = RepositoryTree.Src;

        return
        [
            .. RepositoryTree.SourceUnder(src)
                .Where(file => Regex.IsMatch(File.ReadAllText(file.FullName), pattern))
                .Select(file => file.FullName[(src.FullName.Length + 1)..])
                .Order(StringComparer.Ordinal),
        ];
    }
}
