using System.Reflection;

using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Testing;

public static class CorpusPairing
{
    public static IReadOnlyList<string> WhereACorpusMeetsAFolder(params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);

        return
        [
            .. assemblies
                .SelectMany(assembly => assembly.GetTypes())
                .Where(type => type.IsPublic || type.IsNestedPublic)
                .SelectMany(type => type
                    .GetMembers(
                        BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .OfType<MethodBase>())
                .Where(TakesBoth)
                .Select(method => $"{method.DeclaringType!.FullName}.{method.Name}")
                .Order(StringComparer.Ordinal),
        ];
    }

    private static bool TakesBoth(MethodBase method)
    {
        var parameters = method.GetParameters();
        return parameters.Any(parameter => parameter.ParameterType == typeof(CorpusDbContext))
            && parameters.Any(parameter => parameter.ParameterType == typeof(DirectoryInfo));
    }
}
