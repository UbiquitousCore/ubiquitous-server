using System.Reflection;

namespace Ubiquitous.Common;

/// <summary>Which build of the server is running, in the form a bug report quotes it.</summary>
public static class ServerVersion
{
    public static string Current { get; } = Describe(
        typeof(ServerVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "unknown",
        typeof(ServerVersion).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "CommitDate")?.Value);

    /// <summary>Git's own short form: enough to find the commit, short enough to read out.</summary>
    private const int RevisionLength = 7;

    public static string Describe(string informationalVersion, string? commitDate)
    {
        var plus = informationalVersion.IndexOf('+', StringComparison.Ordinal);
        var version = plus < 0 ? informationalVersion : informationalVersion[..plus];
        var revision = plus < 0 ? "" : informationalVersion[(plus + 1)..];
        if (revision.Length > RevisionLength)
            revision = revision[..RevisionLength];
        string[] known = [.. new[] { revision, commitDate ?? "" }.Where(part => part.Length > 0)];
        return known.Length == 0 ? version : $"{version} ({string.Join(", ", known)})";
    }
}
