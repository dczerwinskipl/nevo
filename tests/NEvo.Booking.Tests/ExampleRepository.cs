using System.Text.Json;

namespace NEvo.Booking.Tests;

/// <summary>The sources of the examples: the tests start the hosts with the values of their real launch profiles and settings files.</summary>
internal static class ExampleRepository
{
    public static string Root { get; } = FindRoot();

    public static string Example(params string[] path) => Path.Combine([Root, "examples", "ExampleApp", .. path]);

    public static string BookingSystem(params string[] path) => Path.Combine([Root, "examples", "BookingSystem", .. path]);

    /// <summary>The environment variables of a launch profile, as configuration keys.</summary>
    public static Dictionary<string, string> LaunchProfile(string project, string profile) => ProfileIn(Example(project), profile);

    /// <inheritdoc cref="LaunchProfile"/>
    public static Dictionary<string, string> BookingLaunchProfile(string project, string profile) =>
        ProfileIn(BookingSystem(project), profile);

    private static Dictionary<string, string> ProfileIn(string project, string profile)
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(project, "Properties", "launchSettings.json")));
        return settings.RootElement.GetProperty("profiles").GetProperty(profile).GetProperty("environmentVariables").EnumerateObject()
            .ToDictionary(v => v.Name.Replace("__", ":"), v => v.Value.GetString()!);
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "NEvo.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("NEvo.sln was not found above the test output.");
    }
}
