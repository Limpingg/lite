using System.Reflection;

namespace LiteSynapse;

// The version, for the window title, the Settings page and the first line of each session in the log - so a
// screenshot or a pasted log always says which version it came from.
internal static class AppInfo
{
	public static readonly string Version =
		typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
}
