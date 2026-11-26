using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

public class ApplicationHomeTests
{
    [Fact]
    public void A_launch_with_no_home_is_this_users()
    {
        var expected = ApplicationHome.OfThisUser().Folder.FullName;

        ApplicationHome.FromLaunch(null).Folder.FullName.ShouldBe(expected);
        ApplicationHome.FromLaunch("").Folder.FullName.ShouldBe(expected);
        ApplicationHome.FromLaunch("something else").Folder.FullName.ShouldBe(expected);
        ApplicationHome.FromLaunch("--homeless").Folder.FullName.ShouldBe(expected);
    }

    [Fact]
    public void Every_pointer_of_this_user_is_kept_in_the_one_profile_folder()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            CorpusLocation.ApplicationFolderName);

        ApplicationHome.ProfileFolder().FullName.ShouldBe(expected);
        ApplicationHome.OfThisUser().Folder.FullName.ShouldBe(expected);
        CorpusLocation.OfThisUser().Fallback.FullName.ShouldBe(expected);
        ClaudeCodeLocation.OfThisUser().Setting.Directory!.FullName.ShouldBe(expected);
    }

    [Fact]
    public void A_home_on_the_launch_line_holds_both_pointers_and_the_first_corpus()
    {
        using var folder = new TemporaryFolder();

        var home = ApplicationHome.FromLaunch($"--home {folder.Folder.FullName}");

        home.Folder.FullName.ShouldBe(folder.Folder.FullName);
        home.Corpus.Setting.FullName.ShouldBe(Path.Combine(folder.Folder.FullName, CorpusLocation.SettingName));
        home.Corpus.Fallback.FullName.ShouldBe(folder.Folder.FullName);
        home.ClaudeCode.Setting.FullName.ShouldBe(Path.Combine(folder.Folder.FullName, ClaudeCodeLocation.SettingName));
    }

    [Theory]
    [InlineData("--home")]
    [InlineData("--home \"\"")]
    [InlineData("--home \"unterminated")]
    [InlineData("--home relative\folder")]
    public void A_home_with_nothing_usable_after_it_is_refused(string line) =>
        Should.Throw<ArgumentException>(() => ApplicationHome.FromLaunch(line));
}
