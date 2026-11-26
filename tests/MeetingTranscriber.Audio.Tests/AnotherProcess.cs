using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace MeetingTranscriber.Audio.Tests;

internal static class AnotherProcess
{
    private const string MarkVariable = "MEETING_TRANSCRIBER_MARK";

    private const string TookIt = "held";

    private static readonly TimeSpan WedgedHost = TimeSpan.FromMinutes(2);

    internal static Process Holding(FileInfo mark, FileShare besideIt)
    {
        ArgumentNullException.ThrowIfNull(mark);

        var start = new ProcessStartInfo(
            "powershell.exe",
            "-NoProfile -NonInteractive -EncodedCommand "
                + Convert.ToBase64String(Encoding.Unicode.GetBytes(ScriptFor(besideIt))))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };

        start.Environment[MarkVariable] = mark.FullName;

        return Process.Start(start)
            ?? throw new InvalidOperationException("powershell.exe did not start.");
    }

    internal static Process Waiting()
    {
        var start = new ProcessStartInfo(
            "powershell.exe",
            "-NoProfile -NonInteractive -Command \"Start-Sleep -Seconds 300\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        return Process.Start(start)
            ?? throw new InvalidOperationException("powershell.exe did not start.");
    }

    internal static void HasTakenIt(Process holder)
    {
        ArgumentNullException.ThrowIfNull(holder);

        var reading = Task.Run(holder.StandardOutput.ReadLine);

        reading.Wait(WedgedHost, TestContext.Current.CancellationToken).ShouldBeTrue(
            "the process meant to hold the mark neither took it nor ended, and said nothing at all.");

        var said = reading.Result;

        if (said is null)
        {
            holder.WaitForExit();
            said = $"nothing at all before it ended, exit code {holder.ExitCode}";
        }

        said.ShouldBe(TookIt, "the process meant to hold the mark did not take it.");
    }

    private static string ScriptFor(FileShare besideIt) => $$"""
        $ErrorActionPreference = 'Stop'
        $mark = $env:{{MarkVariable}}
        $waiting = [Diagnostics.Stopwatch]::StartNew()
        $held = $null
        while ($null -eq $held) {
            try {
                $held = [System.IO.File]::Open($mark, 'Open', 'Write', '{{besideIt}}')
            }
            catch {
                if ($waiting.Elapsed.TotalSeconds -ge 2) {
                    [Console]::Out.WriteLine(($_.Exception.Message -replace '\r?\n', ' '))
                    exit 1
                }
                Start-Sleep -Milliseconds 25
            }
        }
        [Console]::Out.WriteLine('{{TookIt}}')
        Start-Sleep -Seconds 300
        """;

    internal static void Kill(Process program)
    {
        try
        {
            if (!program.HasExited)
            {
                program.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ending) when (
            ending is InvalidOperationException or Win32Exception or AggregateException)
        {
        }

        program.WaitForExit();
    }
}
