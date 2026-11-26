namespace MeetingTranscriber.Infrastructure.Tests.Storage;

public class FoldersTests
{
    private const int HoldForMilliseconds = 200;

    [Fact]
    public void A_folder_somebody_is_still_reading_moves_once_they_let_go()
    {
        using var root = new TemporaryFolderUnderTemp();
        var from = Written(root, "from");

        using var reader = new FileStream(
            Path.Combine(from.FullName, "inner", "held.txt"), FileMode.Open, FileAccess.Read);

        Should.Throw<IOException>(() => Directory.Move(from.FullName, Path.Combine(root.Folder.FullName, "never")));

        Exception? lettingGoFailed = null;
        var letting = new Thread(() =>
        {
            Thread.Sleep(HoldForMilliseconds);

            try
            {
                reader.Dispose();
            }
            catch (Exception failed)
            {
                lettingGoFailed = failed;
            }
        });
        letting.Start();

        var to = new DirectoryInfo(Path.Combine(root.Folder.FullName, "to"));
        int refusals;
        try
        {
            refusals = Folders.MoveWaitingOutWhoeverHasIt(from, to, patienceMilliseconds: 10_000);
        }
        finally
        {
            letting.Join();
        }

        lettingGoFailed.ShouldBeNull();

        refusals.ShouldBeGreaterThan(0);

        to.Exists.ShouldBeTrue();
        Directory.Exists(from.FullName).ShouldBeFalse();
        File.ReadAllText(Path.Combine(to.FullName, "inner", "held.txt")).ShouldBe("held");
    }

    [Fact]
    public void A_folder_nobody_lets_go_of_is_a_red_and_not_a_wait()
    {
        using var root = new TemporaryFolderUnderTemp();
        var from = Written(root, "from");
        using var reader = new FileStream(
            Path.Combine(from.FullName, "inner", "held.txt"), FileMode.Open, FileAccess.Read);

        var gaveUp = Should.Throw<IOException>(() => Folders.MoveWaitingOutWhoeverHasIt(
            from,
            new DirectoryInfo(Path.Combine(root.Folder.FullName, "to")),
            patienceMilliseconds: 30));

        gaveUp.Message.ShouldContain(from.FullName);
        gaveUp.Message.ShouldContain("a handle this suite still holds");
        gaveUp.InnerException.ShouldBeOfType<IOException>();
        Directory.Exists(from.FullName).ShouldBeTrue();
    }

    [Fact]
    public void A_refusal_that_is_not_somebody_reading_comes_straight_back()
    {
        using var root = new TemporaryFolderUnderTemp();
        var from = Written(root, "from");
        var occupied = new DirectoryInfo(Path.Combine(root.Folder.FullName, "occupied"));
        occupied.Create();

        var refused = Should.Throw<IOException>(
            () => Folders.MoveWaitingOutWhoeverHasIt(from, occupied, patienceMilliseconds: 30_000));

        refused.InnerException.ShouldBeNull();
        refused.Message.ShouldNotContain("a handle this suite still holds");
        Directory.Exists(from.FullName).ShouldBeTrue();
    }

    [Fact]
    public void A_line_that_is_all_comment_is_prose_and_a_trailing_comment_is_not()
    {
        SourceText.IsProse("// x").ShouldBeTrue();
        SourceText.IsProse("/// x").ShouldBeTrue();
        SourceText.IsProse(" * x").ShouldBeTrue();
        SourceText.IsProse("var x = 1; // y").ShouldBeFalse();
    }

    [Fact]
    public void The_repository_root_is_the_clone_this_binary_was_built_from()
    {
        RepositoryTree.At("CLAUDE.md").Exists.ShouldBeTrue();

        RepositoryTree.Src.EnumerateDirectories()
            .Select(folder => folder.Name)
            .ShouldContain("MeetingTranscriber.Domain");
    }

    private static DirectoryInfo Written(TemporaryFolderUnderTemp root, string name)
    {
        var folder = new DirectoryInfo(Path.Combine(root.Folder.FullName, name));
        folder.CreateSubdirectory("inner");
        File.WriteAllText(Path.Combine(folder.FullName, "inner", "held.txt"), "held");
        return folder;
    }

    private sealed class TemporaryFolderUnderTemp : IDisposable
    {
        public TemporaryFolderUnderTemp()
        {
            Folder = new DirectoryInfo(Path.Combine(
                Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));
            Folder.Create();
        }

        public DirectoryInfo Folder { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Folder.FullName, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
