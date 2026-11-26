using System.Reflection;

namespace MeetingTranscriber.Domain;

public static class DomainAssembly
{
    public static Assembly Reference => typeof(DomainAssembly).Assembly;
}
