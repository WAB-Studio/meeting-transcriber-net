using System.Xml.Linq;

namespace MeetingTranscriber.App.Tests;

public class PackageManifestTests
{
    [Fact]
    public void The_application_declares_the_microphone_it_records_on() =>
        PackageManifest.Declared()
            .ShouldBe(
                [
                    "{http://schemas.microsoft.com/appx/manifest/foundation/windows10"
                    + "/restrictedcapabilities}Capability runFullTrust",
                    "{http://schemas.microsoft.com/appx/manifest/foundation/windows10}"
                    + "DeviceCapability microphone",
                ],
                "channel 1 is the microphone, and a packaged identity that has not declared it is "
                + "refused at IAudioClient activation, so pressing record fails on every install. "
                + "If a capability is missing here, put it back in Package.appxmanifest; if one is "
                + "here that the package does not declare, say on this list what the application "
                + "does with it and what somebody is agreeing to at install.");

    [Fact]
    public void The_application_is_called_what_its_window_calls_it()
    {
        var manifest = PackageManifest.Source();
        var named = XDocument.Load(AppSources.At(Path.Combine("MeetingTranscriber.App", "Strings", "en-US", "Resources.resw")).FullName).Descendants("data")
            .Single(data => data.Attribute("name")?.Value == "Common_TheApplicationsName").Element("value")!.Value;

        manifest.Descendants().Single(element => element.Name.LocalName == "DisplayName")
            .Value.ShouldBe(named);

        var window = manifest.Descendants()
            .Single(element => element.Name.LocalName == "Application"
                && element.Attribute("Id")?.Value == "App");
        var visual = window.Elements().Single(element => element.Name.LocalName == "VisualElements");

        visual.Attribute("DisplayName")?.Value.ShouldBe(named);
        visual.Attribute("Description")?.Value.ShouldBe(named);
    }

    [Fact]
    public void Installing_puts_the_application_on_the_desktop()
    {
        XNamespace desktop7 = "http://schemas.microsoft.com/appx/manifest/desktop/windows10/7";

        var window = PackageManifest.Source().Descendants()
            .Single(element => element.Name.LocalName == "Application"
                && element.Attribute("Id")?.Value == "App");

        var shortcut = window.Descendants(desktop7 + "Shortcut").ShouldHaveSingleItem();

        shortcut.Attribute("File")?.Value.ShouldStartWith("[{Desktop}]");
        window.Descendants(desktop7 + "Extension").Single().Attribute("Category")?.Value
            .ShouldBe("windows.shortcut");
    }

    [Fact]
    public void The_application_declares_an_alias_for_each_face_used_from_outside_the_window() =>
        PackageManifest.AliasesOf(PackageManifest.Source())
            .ShouldBe(
                [
                    "meeting-transcriber-mcp.exe → meeting-transcriber-mcp.exe",
                    "meeting-transcriber.exe → meeting-transcriber.exe",
                ],
                "inside an MSIX the install directory is read-only and its path changes with every "
                + "version, so an alias is the only way a prompt or an MCP client's config file "
                + "reaches either of these. If one is missing here, put it back in "
                + "Package.appxmanifest; if one is here that no face answers, it is a name this "
                + "install takes on the user's PATH for an executable that is not there.");

    [Fact]
    public void The_window_is_the_first_application_the_manifest_declares() =>
        PackageManifest.ApplicationIdsOf(PackageManifest.Source())
            .ShouldBe(
                ["App", "Cli", "Mcp"],
                "tools/MeetingTranscriber.UiProbe/ApplicationId.cs activates the first "
                + "<Application> in this manifest, so the window has to be first and the two "
                + "console faces after it. If this is red because the order moved, the probe is "
                + "about to start a console face and wait for a window that never appears; if it "
                + "is red because an Id arrived, say here what that application is and check "
                + "MeetingTranscriber.App.csproj publishes what it names.");
}
