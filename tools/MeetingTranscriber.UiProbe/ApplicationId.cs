using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace MeetingTranscriber.UiProbe;

// The application id half of an AUMID (`<family name>!<application id>`); Windows supplies the
// family name. The first <Application> is the window, the other two are the console aliases, and
// PackageManifestTests holds that order.
internal static class ApplicationId
{
    private static readonly XNamespace Foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";

    internal static string FromManifest(string manifestPath)
    {
        XDocument document;
        try
        {
            document = XDocument.Load(manifestPath);
        }
        catch (Exception unreadable) when (unreadable is IOException or XmlException)
        {
            throw new ProbeException(
                $"{manifestPath} could not be read: {unreadable.Message} A build writing it right "
                + "now is the usual reason, and that one only needs letting finish. A build that "
                + "stopped part way through it is the other, and that one needs building again.");
        }

        var application = document.Root?
            .Element(Foundation + "Applications")?
            .Elements(Foundation + "Application")
            .FirstOrDefault()
            ?? throw new ProbeException($"{manifestPath} declares no <Application>.");

        return application.Attribute("Id")?.Value
            ?? throw new ProbeException($"{manifestPath}: <Application> has no Id.");
    }
}
