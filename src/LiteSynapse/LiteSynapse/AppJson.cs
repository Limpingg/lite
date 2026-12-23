using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace LiteSynapse;

// What System.Text.Json has to know about LiteSynapse's stored classes (which properties, in which order, with
// which attributes), written out when the program is built. Before, it was worked out by looking at the classes
// while the program started (reflection), which was the slowest single step of every start.
//
// Only the description is generated (Metadata): reading and writing is done by the same System.Text.Json code as
// before, so every file comes out byte for byte the same and reads the same (JsonContextTests compares the two).
//
// A class that is stored needs a line here, unless a class that is listed holds it: a mouse profile, a macro and
// the lighting come with ProfileStore.
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(ProfileStore))]
[JsonSerializable(typeof(List<GameRule>))]
[JsonSerializable(typeof(Dictionary<string, BaseKey>))]
[JsonSerializable(typeof(UiPrefs))]
[JsonSerializable(typeof(List<int>))]
[JsonSerializable(typeof(Dictionary<string, PerfLedger.Entry>))]
internal sealed partial class AppJsonContext : JsonSerializerContext
{
}

// The settings JSON is read and written with. Not part of AppJsonContext: the order in which the two halves of a
// partial class set up their static fields is not defined, and these need AppJsonContext.Default to be there.
internal static class AppJson
{
	// The data files (Cfg.Load, Cfg.Save): indented, and a property is found whatever the case of its name.
	public static readonly JsonSerializerOptions Files = With(new JsonSerializerOptions
	{
		WriteIndented = true,
		PropertyNameCaseInsensitive = true
	});

	// System.Text.Json's own defaults: the copy of a profile, a file that is imported, the performance ledger.
	public static readonly JsonSerializerOptions Plain = With(new JsonSerializerOptions());

	// The same, indented: a profile or a macro that is exported.
	public static readonly JsonSerializerOptions Indented = With(new JsonSerializerOptions
	{
		WriteIndented = true
	});

	// Read-only from here on, which is also what lets the options keep each class's description once it is made.
	private static JsonSerializerOptions With(JsonSerializerOptions options)
	{
		options.TypeInfoResolver = AppJsonContext.Default;
		options.MakeReadOnly();
		return options;
	}

	// The description of a class as the data files use it. Throws NotSupportedException for a class AppJsonContext
	// does not know.
	public static JsonTypeInfo<T> File<T>()
	{
		return (JsonTypeInfo<T>)Files.GetTypeInfo(typeof(T));
	}
}
