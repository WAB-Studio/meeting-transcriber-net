using System.Diagnostics;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

public class CorpusLocationTests
{
    private static readonly UtcTimestamp When =
        UtcTimestamp.From(new DateTimeOffset(2026, 8, 18, 10, 0, 0, TimeSpan.Zero));

    private static readonly string PackageContainer = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local", "Packages");

    [Fact]
    public void Under_a_folder_the_pointer_and_the_first_corpus_are_in_it()
    {
        using var folder = new TemporaryFolder();

        var location = CorpusLocation.Under(folder.Folder);

        location.Setting.FullName.ShouldBe(Path.Combine(folder.Folder.FullName, CorpusLocation.SettingName));
        location.Fallback.FullName.ShouldBe(folder.Folder.FullName);
    }

    [Fact]
    public void With_nobody_having_chosen_the_corpus_is_directly_under_the_users_profile()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            CorpusLocation.ApplicationFolderName);

        var location = CorpusLocation.OfThisUser();

        location.Fallback.FullName.ShouldBe(expected);
        location.Setting.FullName.ShouldBe(Path.Combine(expected, CorpusLocation.SettingName));
    }

    [Fact]
    public void No_folder_the_application_would_write_a_corpus_in_is_under_app_data()
    {
        var location = CorpusLocation.OfThisUser();

        foreach (var doomed in
            CorpusLocation.ApplicationDataFolders().Append(PackageContainer))
        {
            CorpusLocation.GoesWhenThePackageDoes(doomed)
                .ShouldBeTrue($"A corpus in '{doomed}' goes when the package does.");
            Under(location.Fallback.FullName, doomed)
                .ShouldBeFalse($"The corpus would be under '{doomed}'.");
            Under(location.Setting.FullName, doomed)
                .ShouldBeFalse($"The file saying where the corpus is would be under '{doomed}'.");
        }

        CorpusLocation.GoesWhenThePackageDoes(location.Fallback.FullName).ShouldBeFalse();
        CorpusLocation.GoesWhenThePackageDoes(location.Setting.Directory!.FullName).ShouldBeFalse();
    }

    [Fact]
    public void The_folders_refused_are_the_ones_Windows_itself_names()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        CorpusLocation.ApplicationDataFolders().ShouldBe(
            [
                Path.Combine(profile, "AppData"),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void An_application_data_folder_kept_off_the_profile_is_refused_like_any_other()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        var moved = new[] { Path.Combine(elsewhere.Root.FullName, "UserData") };

        CorpusLocation.GoesWhenThePackageDoes(Path.Combine(moved[0], "Meetings"), moved)
            .ShouldBeTrue();
        CorpusLocation.GoesWhenThePackageDoes(
            Path.Combine(elsewhere.Root.FullName, "Meetings"), moved).ShouldBeFalse();
    }

    [Fact]
    public void A_first_corpus_is_never_put_under_app_data()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        var virtualized = new DirectoryInfo(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            CorpusLocation.ApplicationFolderName));

        var resolved = new CorpusLocation(
            new FileInfo(Path.Combine(elsewhere.Root.FullName, CorpusLocation.SettingName)),
            virtualized).Resolve();

        resolved.Refusal.ShouldBe(CorpusRefusal.GoesWhenThePackageDoes);
        resolved.Path.ShouldBe(virtualized.FullName);
        resolved.Folder.ShouldBeNull();
    }

    [Fact]
    public void A_folder_under_the_users_application_data_goes_when_the_package_does()
    {
        var applicationData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData");
        var container = PackageContainer;

        foreach (var doomed in new[]
        {
            container,
            Path.Combine(container, "Publisher.App_1abc", "LocalState"),
            Path.Combine(container, "Publisher.App_1abc", "LocalCache", "Local", "MeetingTranscriber"),
            Path.Combine(container.ToUpperInvariant(), "PUBLISHER.APP_1ABC", "LOCALCACHE"),
            applicationData,
            Path.Combine(applicationData, "Local", CorpusLocation.ApplicationFolderName),
            Path.Combine(applicationData, "Roaming", CorpusLocation.ApplicationFolderName),
            Path.Combine(applicationData, "LocalLow", CorpusLocation.ApplicationFolderName),
            Path.Combine(applicationData, "Local", "Temp", "corpus"),
        })
        {
            CorpusLocation.GoesWhenThePackageDoes(doomed)
                .ShouldBeTrue($"'{doomed}' is under '{applicationData}'.");
        }
    }

    [Fact]
    public void A_folder_outside_it_survives_the_package()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        foreach (var outside in new[]
        {
            Path.Combine(profile, CorpusLocation.ApplicationFolderName),
            Path.Combine(profile, "Documents", "Meetings"),
            Path.Combine(profile, "Packages", "MeetingTranscriber"),
            @"D:\archives\AppData\Local\Packages\Meetings",
            @"D:\archives\AppData\Roaming\Meetings",
            @"D:\Corpus",
        })
        {
            CorpusLocation.GoesWhenThePackageDoes(outside)
                .ShouldBeFalse($"'{outside}' is somebody's own folder.");
        }
    }

    [Fact]
    public void A_folder_that_only_leads_into_the_container_goes_with_it_too()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        var link = Path.Combine(elsewhere.Root.FullName, "corpus");
        var inside = Path.Combine(
            PackageContainer,
            $"MeetingTranscriber.Fabricated_{Guid.NewGuid():n}",
            "LocalCache");

        Junction(link, inside);

        CorpusLocation.GoesWhenThePackageDoes(link).ShouldBeTrue();
        Naming(elsewhere, link).Resolve().Refusal.ShouldBe(CorpusRefusal.GoesWhenThePackageDoes);
    }

    [Fact]
    public void A_folder_that_leads_into_the_container_through_another_link_goes_with_it_too()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        var first = Path.Combine(elsewhere.Root.FullName, "corpus");
        var second = Path.Combine(elsewhere.Root.FullName, "company-data");
        var inside = Path.Combine(
            PackageContainer,
            $"MeetingTranscriber.Fabricated_{Guid.NewGuid():n}",
            "LocalCache");

        Junction(second, inside);
        Junction(first, second);

        CorpusLocation.GoesWhenThePackageDoes(first).ShouldBeTrue();
        Naming(elsewhere, first).Resolve().Refusal.ShouldBe(CorpusRefusal.GoesWhenThePackageDoes);
    }

    [Fact]
    public void A_loop_of_links_is_answered_rather_than_followed()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        var here = Path.Combine(elsewhere.Root.FullName, "here");
        var there = Path.Combine(elsewhere.Root.FullName, "there");

        Junction(here, there);
        Junction(there, here);

        CorpusLocation.GoesWhenThePackageDoes(here).ShouldBeFalse();
    }

    [Fact]
    public void The_corpus_opens_where_the_setting_says()
    {
        using var moved = new CorpusOutsideApplicationData("corpus-location");
        var corpus = Corpus(moved);
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        var location = At(elsewhere);

        location.Choose(corpus);

        var resolved = location.Resolve();
        resolved.Refusal.ShouldBeNull();
        resolved.Folder!.FullName.ShouldBe(corpus.FullName);
    }

    [Fact]
    public void The_same_folder_opens_again_the_next_time_the_application_starts()
    {
        using var moved = new CorpusOutsideApplicationData("corpus-location");
        var corpus = Corpus(moved);
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");

        At(elsewhere).Choose(corpus);

        At(elsewhere).Resolve().Folder!.FullName.ShouldBe(corpus.FullName);
    }

    [Fact]
    public void A_folder_that_does_not_answer_is_refused_naming_it()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        var gone = Path.Combine(elsewhere.Root.FullName, "on-a-disk-nobody-plugged-in");
        var location = Naming(elsewhere, gone);

        var resolved = location.Resolve();

        resolved.Refusal.ShouldBe(CorpusRefusal.FolderDoesNotAnswer);
        resolved.Path.ShouldBe(gone);
        resolved.Folder.ShouldBeNull();
    }

    [Fact]
    public void A_folder_that_is_not_there_never_becomes_a_second_empty_corpus()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        var gone = new DirectoryInfo(Path.Combine(elsewhere.Root.FullName, "unplugged"));
        var location = Naming(elsewhere, gone.FullName);

        location.Resolve().Refusal.ShouldNotBeNull();

        Directory.Exists(gone.FullName).ShouldBeFalse();
        CorpusDatabase.HoldsACorpus(location.Fallback).ShouldBeFalse();
        Directory.Exists(location.Fallback.FullName).ShouldBeFalse();
    }

    [Fact]
    public void A_folder_with_no_corpus_in_it_is_refused_rather_than_filled_with_a_new_one()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        using var empty = new CorpusOutsideApplicationData("corpus-location");

        var resolved = Naming(elsewhere, empty.Root.FullName).Resolve();

        resolved.Refusal.ShouldBe(CorpusRefusal.NoCorpusInTheFolder);
        resolved.Path.ShouldBe(empty.Root.FullName);
        File.Exists(Path.Combine(empty.Root.FullName, CorpusDatabase.DatabaseName)).ShouldBeFalse();
    }

    [Fact]
    public void A_folder_a_person_picks_is_held_to_the_same_rules_as_one_the_setting_names()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        using var empty = new CorpusOutsideApplicationData("corpus-location");

        var gone = new DirectoryInfo(
            Path.Combine(elsewhere.Root.FullName, "on-a-disk-nobody-plugged-in"));
        var noCorpus = new DirectoryInfo(empty.Root.FullName);
        var underAppData = new DirectoryInfo(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "AppData", "Local", CorpusLocation.ApplicationFolderName));

        foreach (var (folder, expected) in new (DirectoryInfo Folder, CorpusRefusal Refusal)[]
        {
            (gone, CorpusRefusal.FolderDoesNotAnswer),
            (noCorpus, CorpusRefusal.NoCorpusInTheFolder),
            (underAppData, CorpusRefusal.GoesWhenThePackageDoes),
        })
        {
            var picked = CorpusLocation.Inspect(folder);
            var named = Naming(elsewhere, folder.FullName).Resolve();

            picked.Refusal.ShouldBe(expected);
            picked.Refusal.ShouldBe(named.Refusal);
            picked.Path.ShouldBe(named.Path);
        }
    }

    [Fact]
    public void A_named_folder_is_held_to_what_a_picked_one_is()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        using var empty = new CorpusOutsideApplicationData("corpus-location");
        using var whole = new CorpusOutsideApplicationData("corpus-location");

        var gone = new DirectoryInfo(
            Path.Combine(elsewhere.Root.FullName, "on-a-disk-nobody-plugged-in"));
        var noCorpus = new DirectoryInfo(empty.Root.FullName);
        var underAppData = new DirectoryInfo(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "AppData", "Local", CorpusLocation.ApplicationFolderName));
        var hasACorpus = Corpus(whole);

        foreach (var folder in new[] { gone, noCorpus, underAppData, hasACorpus })
        {
            var picked = CorpusLocation.Inspect(folder);
            var named = CorpusLocation.At(folder).Resolve();

            named.Refusal.ShouldBe(picked.Refusal);
            named.Path.ShouldBe(picked.Path);
            named.HoldsACorpus.ShouldBe(picked.HoldsACorpus);
        }
    }

    [Fact]
    public void A_corpus_file_of_no_bytes_is_not_a_corpus()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        using var halfMade = new CorpusOutsideApplicationData("corpus-location");
        File.WriteAllBytes(Path.Combine(halfMade.Root.FullName, CorpusDatabase.DatabaseName), []);

        Naming(elsewhere, halfMade.Root.FullName).Resolve().Refusal
            .ShouldBe(CorpusRefusal.NoCorpusInTheFolder);
    }

    [Fact]
    public void A_corpus_under_the_users_application_data_is_refused_though_it_is_there_and_whole()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        var doomed = new DirectoryInfo(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            $"{CorpusLocation.ApplicationFolderName}.Fabricated_{Guid.NewGuid():n}"));
        doomed.Create();

        try
        {
            using (CorpusDatabase.OpenMigrated(doomed))
            {
            }

            CorpusDatabase.HoldsACorpus(doomed).ShouldBeTrue();

            var resolved = Naming(elsewhere, doomed.FullName).Resolve();

            resolved.Refusal.ShouldBe(CorpusRefusal.GoesWhenThePackageDoes);
            resolved.Path.ShouldBe(doomed.FullName);
            resolved.Folder.ShouldBeNull();
        }
        finally
        {
            CorpusDatabase.ClearPoolsFor(doomed);
            try
            {
                doomed.Delete(recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("corpus")]
    [InlineData(@"..\corpus")]
    [InlineData("not a path at all")]
    public void A_setting_saying_nothing_usable_is_refused_and_not_read_as_nobody_having_chosen(
        string written)
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        var location = At(elsewhere);
        File.WriteAllText(location.Setting.FullName, written);

        var resolved = location.Resolve();

        resolved.Refusal.ShouldBe(CorpusRefusal.SettingSaysNothingUsable);
        resolved.Path.ShouldBe(location.Setting.FullName);
        CorpusDatabase.HoldsACorpus(location.Fallback).ShouldBeFalse();
    }

    [Fact]
    public void With_no_setting_at_all_the_folder_the_application_keeps_its_own_data_in_is_the_answer()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        var location = At(elsewhere);

        var resolved = location.Resolve();

        resolved.Refusal.ShouldBeNull();
        resolved.Folder!.FullName.ShouldBe(location.Fallback.FullName);
    }

    [Fact]
    public void Somewhere_the_application_would_put_a_corpus_says_whether_one_is_there_yet()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        var location = At(elsewhere);

        var firstRun = location.Resolve();
        firstRun.Refusal.ShouldBeNull();
        firstRun.HoldsACorpus.ShouldBeFalse();

        location.Fallback.Create();
        using (CorpusDatabase.OpenMigrated(location.Fallback))
        {
        }

        try
        {
            location.Resolve().HoldsACorpus.ShouldBeTrue();

            CorpusDatabase.ClearPoolsFor(location.Fallback);
            Directory.Delete(location.Fallback.FullName, recursive: true);

            var afterTheDrag = location.Resolve();
            afterTheDrag.HoldsACorpus.ShouldBeFalse();
            afterTheDrag.Path.ShouldBe(location.Fallback.FullName);
        }
        finally
        {
            CorpusDatabase.ClearPoolsFor(location.Fallback);
        }
    }

    [Fact]
    public void A_corpus_the_setting_names_says_it_is_already_there()
    {
        using var moved = new CorpusOutsideApplicationData("corpus-location");
        var corpus = Corpus(moved);
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        var location = At(elsewhere);

        location.Choose(corpus);

        location.Resolve().HoldsACorpus.ShouldBeTrue();
    }

    [Fact]
    public void Recording_where_the_corpus_is_leaves_no_half_written_pointer()
    {
        using var moved = new CorpusOutsideApplicationData("corpus-location");
        var corpus = Corpus(moved);
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        var location = At(elsewhere);

        location.Choose(corpus);

        File.ReadAllText(location.Setting.FullName).ShouldBe(corpus.FullName);
        location.Setting.Directory!.EnumerateFiles()
            .Select(file => file.Name)
            .ShouldBe([CorpusLocation.SettingName]);
    }

    [Fact]
    public void A_named_location_refuses_to_have_a_choice_recorded_on_it()
    {
        using var whole = new CorpusOutsideApplicationData("corpus-location");
        Corpus(whole);

        var location = CorpusLocation.At(whole.Root);

        Should.Throw<InvalidOperationException>(() => location.Choose(whole.Root));
    }

    [Fact]
    public void A_folder_the_next_start_would_refuse_cannot_be_recorded_as_where_the_corpus_is()
    {
        using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
        using var empty = new CorpusOutsideApplicationData("corpus-location");
        var location = At(elsewhere);

        Should.Throw<ArgumentException>(() => location.Choose(empty.Root));

        File.Exists(location.Setting.FullName).ShouldBeFalse();
    }

    [Fact]
    public void A_corpus_moved_somewhere_else_keeps_every_path_it_recorded()
    {
        using var before = new CorpusOutsideApplicationData("corpus-location");
        using var after = new CorpusOutsideApplicationData("corpus-location");
        var origin = new DirectoryInfo(Path.Combine(before.Root.FullName, "corpus"));
        var destination = new DirectoryInfo(Path.Combine(after.Root.FullName, "corpus"));
        string transcript;
        string response;
        origin.Create();

        using (var context = CorpusDatabase.OpenMigrated(origin))
        {
            var meeting = Recorded(context);
            transcript = Written(context, meeting, "transcript.md", ArtifactKind.Transcript, "a rendering");
            response = Written(context, meeting, "deepgram.json", ArtifactKind.DeepgramResponse, "{\"paid\":true}");
        }

        CorpusDatabase.ClearPoolsFor(origin);
        Folders.MoveWaitingOutWhoeverHasIt(origin, destination);

        try
        {
            using var elsewhere = new CorpusOutsideApplicationData("corpus-location");
            var location = At(elsewhere);
            location.Choose(destination);

            var resolved = location.Resolve().Folder.ShouldNotBeNull();
            using var context = CorpusDatabase.Open(resolved);

            ArtifactReconciler.Check(context, verifyContents: true).ShouldBeEmpty();
            File.ReadAllText(CorpusFiles.Locate(resolved, transcript).FullName).ShouldBe("a rendering");
            File.ReadAllText(CorpusFiles.Locate(resolved, response).FullName).ShouldBe("{\"paid\":true}");
        }
        finally
        {
            CorpusDatabase.ClearPoolsFor(destination);
        }
    }

    [Fact]
    public void Nothing_the_application_is_built_out_of_asks_the_package_where_to_write()
    {
        var product = RepositoryTree.Src;
        const string PackageLocalFolder = "ApplicationData.Current";

        product.Exists.ShouldBeTrue($"'{product.FullName}' is where the product is.");

        var offenders = product
            .EnumerateFiles("*.cs", SearchOption.AllDirectories)
            .Concat(product.EnumerateFiles("*.xaml", SearchOption.AllDirectories))
            .Where(file => !IsBuildOutput(file))
            .Where(file => Code(file).Contains(PackageLocalFolder, StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(product.FullName, file.FullName))
            .Order(StringComparer.Ordinal)
            .ToList();

        offenders.ShouldBeEmpty(
            $"These reach {PackageLocalFolder}, whose LocalFolder is "
            + @"%LOCALAPPDATA%\Packages\<family>\LocalCache — the folder uninstalling the package "
            + $"deletes. A corpus folder comes from {nameof(CorpusLocation)}, which asks "
            + $"{nameof(Environment)}.{nameof(Environment.GetFolderPath)} and refuses anything "
            + "under this user's application data.");
    }

    private static string Code(FileInfo file) => string.Join(
        Environment.NewLine,
        File.ReadLines(file.FullName)
            .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    private static void Junction(string link, string target)
    {
        using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException("cmd.exe did not start.");

        mklink.WaitForExit();
        mklink.ExitCode.ShouldBe(0, $"mklink said: {mklink.StandardError.ReadToEnd()}");
    }

    private static bool IsBuildOutput(FileInfo file)
    {
        var separator = Path.DirectorySeparatorChar;
        return file.FullName.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
            || file.FullName.Contains($"{separator}bin{separator}", StringComparison.Ordinal);
    }

    private static CorpusLocation At(CorpusOutsideApplicationData folder) => new(
        new FileInfo(Path.Combine(folder.Root.FullName, CorpusLocation.SettingName)),
        new DirectoryInfo(Path.Combine(folder.Root.FullName, CorpusLocation.ApplicationFolderName)));

    private static CorpusLocation Naming(CorpusOutsideApplicationData folder, string path)
    {
        var location = At(folder);
        File.WriteAllText(location.Setting.FullName, path);
        return location;
    }

    private static DirectoryInfo Corpus(CorpusOutsideApplicationData folder)
    {
        using (CorpusDatabase.OpenMigrated(folder.Root))
        {
        }

        return folder.Root;
    }

    private static bool Under(string path, string root)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(path));

        return !Path.IsPathRooted(relative)
            && relative != ".."
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
    }

    private static string Written(
        CorpusDbContext context, Guid meeting, string name, ArtifactKind kind, string text) =>
        DurableArtifact.WriteText(
            context, meeting, kind, CorpusFiles.PathFor(meeting, name), When, text).RelativePath;

    private static Guid Recorded(CorpusDbContext context)
    {
        var meeting = new Meeting
        {
            Id = Guid.NewGuid(),
            Language = "es",
            StartedAt = When,
            SourceProfile = SourceProfile.Multichannel,
            CreatedAt = When,
            UpdatedAt = When,
        };

        context.Meetings.Add(meeting);
        context.SaveChanges();
        return meeting.Id;
    }
}
