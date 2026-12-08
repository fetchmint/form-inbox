using System.Reflection;

namespace FormInbox.Relay;

public static class RelayInfo
{
    public static string Version { get; } =
        typeof(RelayInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";
}
