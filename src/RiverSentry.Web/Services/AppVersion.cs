using System.Reflection;

namespace RiverSentry.Web.Services;

/// <summary>The version shown at the foot of each page: the build's number and the commit it was built from.</summary>
public static class AppVersion
{
    public static string Text { get; } = Read();

    private static string Read()
    {
        var full = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(full)) return "unknown";
        var parts = full.Split('+', 2);
        return parts.Length < 2 || parts[1].Length < 7 ? parts[0] : $"{parts[0]} ({parts[1][..7]})";
    }
}
