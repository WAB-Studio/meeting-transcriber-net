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
}
