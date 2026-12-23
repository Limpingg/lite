using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Xunit;

namespace LiteSynapse.Tests;

// LiteSynapse reads and writes its JSON with a description of its classes that is generated when it is built
// (AppJsonContext). Before 1.2.35 System.Text.Json worked that description out by reflection while the program ran.
// These tests run the two side by side - "old" is the code as it was: the same settings and no context - and ask for
// the same bytes written, the same objects read (every field) and the same errors, on the data files the installer
// ships and on everything a file could hold that is odd.
//
// To run them against another data folder as well (your own, say), put its path in LITESYNAPSE_JSON_TEST_DIR.
public class JsonContextTests
{
	// The old ways, as the code had them. "plain" was a call without settings.
	private static readonly JsonSerializerOptions OldFiles = new JsonSerializerOptions
	{
		WriteIndented = true,
		PropertyNameCaseInsensitive = true
	};

	private static readonly JsonSerializerOptions OldIndented = new JsonSerializerOptions
	{
		WriteIndented = true
	};

	private static readonly string[] Ways = { "files", "plain", "indented" };

	// Every class LiteSynapse hands to the serializer as a whole document: the data files (Cfg.Load and Cfg.Save), a
	// profile that is copied, imported or exported, a macro that is exported, the performance ledger.
	private static readonly Type[] Roots =
	{
		typeof(AppSettings), typeof(ProfileStore), typeof(List<GameRule>), typeof(Dictionary<string, BaseKey>), typeof(UiPrefs),
		typeof(List<int>), typeof(Dictionary<string, PerfLedger.Entry>), typeof(MouseProfile), typeof(Macro), typeof(MouseLightingSettings),
		typeof(GameRule), typeof(KeyTarget), typeof(MacroStep), typeof(BaseKey), typeof(PerfLedger.Entry), typeof(List<Macro>)
	};

	private static readonly (string File, Type Type)[] DataFiles =
	{
		("settings.json", typeof(AppSettings)), ("profiles.json", typeof(ProfileStore)), ("games.json", typeof(List<GameRule>)),
		("calibration.json", typeof(Dictionary<string, BaseKey>)), ("tabs.json", typeof(List<int>)), ("ui.json", typeof(UiPrefs)),
		("perf-applied.json", typeof(Dictionary<string, PerfLedger.Entry>))
	};

	// ---- the two ways, exactly as the program calls them ----

	private static T ReadAs<T>(string json, string way, bool old)
	{
		switch (way)
		{
		case "files":
			return old ? JsonSerializer.Deserialize<T>(json, OldFiles) : JsonSerializer.Deserialize(json, AppJson.File<T>());
		case "plain":
			return old ? JsonSerializer.Deserialize<T>(json) : JsonSerializer.Deserialize<T>(json, AppJson.Plain);
		default:
			return old ? JsonSerializer.Deserialize<T>(json, OldIndented) : JsonSerializer.Deserialize<T>(json, AppJson.Indented);
		}
	}

	private static byte[] WriteAs<T>(T value, string way, bool old)
	{
		switch (way)
		{
		case "files":
			using (MemoryStream stream = new MemoryStream())
			{
				if (old)
				{
					JsonSerializer.Serialize(stream, value, OldFiles);
				}
				else
				{
					JsonSerializer.Serialize(stream, value, AppJson.File<T>());
				}
				return stream.ToArray();
			}
		case "plain":
			return Encoding.UTF8.GetBytes(old ? JsonSerializer.Serialize(value) : JsonSerializer.Serialize(value, AppJson.Plain));
		default:
			return Encoding.UTF8.GetBytes(old ? JsonSerializer.Serialize(value, OldIndented) : JsonSerializer.Serialize(value, AppJson.Indented));
		}
	}

	// What comes of reading a text and writing the result again: the error, or every field that was read and every
	// byte that was written.
	private static string OutcomeOf<T>(string json, string way, bool readOld, bool writeOld)
	{
		T value;
		try
		{
			value = ReadAs<T>(json, way, readOld);
		}
		catch (Exception ex)
		{
			return "read throws " + ex.GetType().FullName + ": " + ex.Message;
		}
		try
		{
			byte[] bytes = WriteAs(value, way, writeOld);
			return Dump(value) + "\nwritten, " + bytes.Length + " bytes:\n" + Encoding.UTF8.GetString(bytes);
		}
		catch (Exception ex)
		{
			return Dump(value) + "\nwrite throws " + ex.GetType().FullName + ": " + ex.Message;
		}
	}

	private static byte[] WriteOf<T>(object value, string way, bool old)
	{
		return WriteAs((T)value, way, old);
	}

	private static readonly Dictionary<(string, Type), MethodInfo> Generic = new Dictionary<(string, Type), MethodInfo>();

	private static object Call(string method, Type type, params object[] args)
	{
		MethodInfo m;
		lock (Generic)
		{
			if (!Generic.TryGetValue((method, type), out m))
			{
				m = typeof(JsonContextTests).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static).MakeGenericMethod(type);
				Generic[(method, type)] = m;
			}
		}
		try
		{
			return m.Invoke(null, args);
		}
		catch (TargetInvocationException ex)
		{
			throw ex.InnerException;
		}
	}

	private static string Outcome(Type type, string json, string way, bool readOld, bool writeOld)
	{
		return (string)Call(nameof(OutcomeOf), type, json, way, readOld, writeOld);
	}

	private static byte[] Write(Type type, object value, string way, bool old)
	{
		return (byte[])Call(nameof(WriteOf), type, value, way, old);
	}

	// Reads and writes one text both ways, in every way the program has. Returns what the old way did with the data
	// files' settings.
	private static string Same(Type type, string json, string what, List<string> problems, bool crossed = false)
	{
		string first = null;
		foreach (string way in Ways)
		{
			string old = Outcome(type, json, way, readOld: true, writeOld: true);
			first ??= old;
			Check(old, Outcome(type, json, way, readOld: false, writeOld: false), "generated", type, way, what, json, problems);
			if (crossed)
			{
				// Tells a difference in reading from one in writing.
				Check(old, Outcome(type, json, way, readOld: false, writeOld: true), "read generated, written old", type, way, what, json, problems);
				Check(old, Outcome(type, json, way, readOld: true, writeOld: false), "read old, written generated", type, way, what, json, problems);
			}
		}
		return first;
	}

	private static void Check(string old, string now, string label, Type type, string way, string what, string json, List<string> problems)
	{
		if (old == now)
		{
			return;
		}
		int at = 0;
		while (at < old.Length && at < now.Length && old[at] == now[at])
		{
			at++;
		}
		problems.Add($"{Short(type)}, {way}, {what} ({label}): differs at {at}\n  text: {Cut(json, 0)}\n  old:  {Cut(old, at - 60)}\n  new:  {Cut(now, at - 60)}");
	}

	private static string Cut(string s, int from)
	{
		from = Math.Max(0, Math.Min(from, s.Length));
		return s.Substring(from, Math.Min(240, s.Length - from)).Replace("\r", "\\r").Replace("\n", "\\n");
	}

	private static string Short(Type t)
	{
		return t.IsGenericType ? t.Name.Substring(0, t.Name.IndexOf('`')) + "<" + string.Join(",", t.GetGenericArguments().Select(Short)) + ">" : t.Name;
	}

	private static void None(List<string> problems, int cases)
	{
		Assert.True(problems.Count == 0, problems.Count + " of " + cases + " differ. The first:\n" + string.Join("\n", problems.Take(5)));
	}

	// ---- every field of an object, for "the same was read" ----

	private static readonly Dictionary<Type, FieldInfo[]> Fields = new Dictionary<Type, FieldInfo[]>();

	private static string Dump(object o)
	{
		StringBuilder sb = new StringBuilder();
		Dump(o, sb);
		return sb.ToString();
	}

	private static void Dump(object o, StringBuilder sb)
	{
		switch (o)
		{
		case null:
			sb.Append("null");
			return;
		case string s:
			sb.Append('"');
			foreach (char c in s)
			{
				if (c >= ' ' && c < 127 && c != '"' && c != '\\')
				{
					sb.Append(c);
				}
				else
				{
					sb.Append("\\u").Append(((int)c).ToString("X4"));
				}
			}
			sb.Append('"');
			return;
		case JsonElement e:
			sb.Append("json ").Append(e.ValueKind).Append(' ').Append(e.ValueKind == JsonValueKind.Undefined ? "" : e.GetRawText());
			return;
		case DateTime d:
			sb.Append("date ").Append(d.Ticks).Append(' ').Append(d.Kind);
			return;
		}
		Type t = o.GetType();
		if (t.IsPrimitive || t.IsEnum || o is decimal)
		{
			sb.Append(t.Name).Append(' ').Append(Convert.ToString(o, CultureInfo.InvariantCulture));
			return;
		}
		if (o is IDictionary map)
		{
			sb.Append(Short(t)).Append(" by ").Append(t.GetProperty("Comparer")?.GetValue(o)?.GetType().Name).Append(" {");
			foreach (DictionaryEntry entry in map)
			{
				Dump(entry.Key, sb);
				sb.Append(": ");
				Dump(entry.Value, sb);
				sb.Append(", ");
			}
			sb.Append('}');
			return;
		}
		if (o is IEnumerable list)
		{
			sb.Append(Short(t)).Append(" [");
			foreach (object item in list)
			{
				Dump(item, sb);
				sb.Append(", ");
			}
			sb.Append(']');
			return;
		}
		Assert.True(IsOurs(t), "JsonContextTests cannot list the fields of a " + t);
		FieldInfo[] fields;
		lock (Fields)
		{
			if (!Fields.TryGetValue(t, out fields))
			{
				fields = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).OrderBy((FieldInfo f) => f.MetadataToken).ToArray();
				Fields[t] = fields;
			}
		}
		sb.Append(t.Name).Append(" (");
		foreach (FieldInfo f in fields)
		{
			sb.Append(f.Name).Append(" = ");
			Dump(f.GetValue(o), sb);
			sb.Append("; ");
		}
		sb.Append(')');
	}

	// ---- the classes, and objects of them with everything set ----

	private static bool IsOurs(Type t)
	{
		return t.Assembly == typeof(AppSettings).Assembly && t.Namespace == typeof(AppSettings).Namespace;
	}

	// The roots and every class they hold, however deep.
	private static List<Type> Closure()
	{
		List<Type> all = new List<Type>();
		void Add(Type t)
		{
			if (all.Contains(t))
			{
				return;
			}
			all.Add(t);
			foreach (Type arg in t.IsGenericType ? t.GetGenericArguments() : Type.EmptyTypes)
			{
				Add(arg);
			}
			if (!IsOurs(t))
			{
				return;
			}
			foreach (PropertyInfo p in t.GetProperties(BindingFlags.Instance | BindingFlags.Public))
			{
				if (p.GetIndexParameters().Length == 0)
				{
					Add(p.PropertyType);
				}
			}
		}
		foreach (Type root in Roots)
		{
			Add(root);
		}
		return all;
	}

	private static readonly string[] Texts =
	{
		"plain", "two words", "<a href='x'>R&D</a>", "say \"hi\" \\ and /", "plus+ caf\u00e9 \u00f1", "\u65e5\u672c\u8a9e", "smile \ud83d\ude00.", "tab\tline\nreturn\r.",
		"\u0001\u001f\u007f\u0080\u2028\u2029", "", " space at both ends ", new string('x', 300) + "\u00e9"
	};

	private static readonly int[] Ints = { 1, -2, 1000, 0, int.MaxValue, int.MinValue, 16000, 65535, -1 };

	private static readonly DateTime[] Dates =
	{
		new DateTime(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc).AddTicks(1234567), new DateTime(2024, 2, 29, 23, 59, 59, DateTimeKind.Local),
		new DateTime(1999, 12, 31, 0, 0, 0, DateTimeKind.Unspecified), DateTime.MinValue, DateTime.MaxValue
	};

	// What a newer or older version could have left in a file: kept as it is in ExtraData.
	private static readonly string[] Unknown =
	{
		"1", "-1.50", "1e3", "\"text \\u00e9 <b>\"", "true", "false", "null", "[]", "{}", "[1, \"a\", null, {\"b\": [true]}]",
		"{ \"Deep\": { \"Deeper\": [ 1.0, 2.50 ] }, \"n\": null }", "12345678901234567890.123456789"
	};

	private static readonly string[] KeyEnds = { "", " \u00e9", " <&>", " \"q\"", " a/b\\c", " +" };

	private sealed class Filler
	{
		private readonly int count;

		private int n;

		// count: how many items a list or a dictionary gets.
		public Filler(int count)
		{
			this.count = count;
		}

		public object Make(Type t, int depth)
		{
			if (Nullable.GetUnderlyingType(t) != null)
			{
				return Make(Nullable.GetUnderlyingType(t), depth);
			}
			if (t == typeof(string))
			{
				return Texts[n++ % Texts.Length];
			}
			if (t == typeof(bool))
			{
				return true;
			}
			if (t == typeof(int))
			{
				return Ints[n++ % Ints.Length];
			}
			if (t == typeof(DateTime))
			{
				return Dates[n++ % Dates.Length];
			}
			if (t == typeof(JsonElement))
			{
				using JsonDocument doc = JsonDocument.Parse(Unknown[n++ % Unknown.Length]);
				return doc.RootElement.Clone();
			}
			if (t.IsEnum)
			{
				Array values = Enum.GetValues(t);
				return values.GetValue(values.Length - 1);
			}
			if (t.IsPrimitive)
			{
				return Convert.ChangeType(3 + n++ % 90, t, CultureInfo.InvariantCulture);
			}
			if (depth <= 0)
			{
				return null;
			}
			if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
			{
				IList list = (IList)Activator.CreateInstance(t);
				for (int i = 0; i < count; i++)
				{
					list.Add(Make(t.GetGenericArguments()[0], depth - 1));
				}
				return list;
			}
			if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>) && t.GetGenericArguments()[0] == typeof(string))
			{
				IDictionary map = (IDictionary)Activator.CreateInstance(t);
				for (int i = 0; i < count; i++)
				{
					string key = "k" + n + KeyEnds[n++ % KeyEnds.Length];
					map[key] = Make(t.GetGenericArguments()[1], depth - 1);
				}
				return map;
			}
			// A property of a kind no stored class has today: say so, so that it gets looked at.
			Assert.True(IsOurs(t) && t.GetConstructor(Type.EmptyTypes) != null, "JsonContextTests cannot make a " + t);
			object o = Activator.CreateInstance(t);
			foreach (PropertyInfo p in t.GetProperties(BindingFlags.Instance | BindingFlags.Public).OrderBy((PropertyInfo p) => p.MetadataToken))
			{
				if (p.CanWrite && p.SetMethod.IsPublic && p.GetIndexParameters().Length == 0)
				{
					p.SetValue(o, Make(p.PropertyType, depth - 1));
				}
			}
			return o;
		}
	}

	// Nothing set that can be null.
	private static object Bare(Type t)
	{
		object o = Activator.CreateInstance(t);
		foreach (PropertyInfo p in t.GetProperties(BindingFlags.Instance | BindingFlags.Public))
		{
			if (IsOurs(t) && p.CanWrite && p.SetMethod.IsPublic && p.GetIndexParameters().Length == 0 && !p.PropertyType.IsValueType)
			{
				p.SetValue(o, null);
			}
		}
		return o;
	}

	private static IEnumerable<(string What, object Value)> Samples(Type type)
	{
		yield return ("new", Activator.CreateInstance(type));
		yield return ("nothing set", Bare(type));
		yield return ("null", null);
		yield return ("one level", new Filler(2).Make(type, 1));
		yield return ("two levels", new Filler(3).Make(type, 2));
		yield return ("all of it", new Filler(2).Make(type, 8));
		yield return ("all of it, one each", new Filler(1).Make(type, 8));
	}

	private static string FullText(Type type)
	{
		return Encoding.UTF8.GetString(Write(type, new Filler(1).Make(type, 8), "plain", old: true));
	}

	private static string RepoDir()
	{
		DirectoryInfo dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir != null && !File.Exists(Path.Combine(dir.FullName, "installer", "seed-data", "profiles.json")))
		{
			dir = dir.Parent;
		}
		Assert.True(dir != null, "installer/seed-data/profiles.json not found above " + AppContext.BaseDirectory);
		return dir.FullName;
	}

	private static List<(string Path, Type Type)> DataFilesOnDisk()
	{
		List<string> dirs = new List<string>
		{
			Path.Combine(RepoDir(), "installer", "seed-data"),
			Path.Combine(RepoDir(), "LiteSynapse", "data")
		};
		string more = Environment.GetEnvironmentVariable("LITESYNAPSE_JSON_TEST_DIR");
		if (!string.IsNullOrEmpty(more))
		{
			Assert.True(Directory.Exists(more), "LITESYNAPSE_JSON_TEST_DIR is not a folder: " + more);
			dirs.Add(more);
		}
		List<(string, Type)> found = new List<(string, Type)>();
		foreach (string dir in dirs.Where(Directory.Exists))
		{
			foreach ((string file, Type type) in DataFiles)
			{
				// The copies LiteSynapse keeps (.bak, the backup folders of a migration) are data files of the same kind.
				// Not the ones it set aside because they could not be read.
				foreach (string path in Directory.GetFiles(dir, file + "*", SearchOption.AllDirectories))
				{
					string name = Path.GetFileName(path);
					if (name == file || (name.StartsWith(file + ".") && !name.Contains(".corrupt") && !name.EndsWith(".tmp")))
					{
						found.Add((path, type));
					}
				}
			}
		}
		return found;
	}

	// ---- the tests ----

	[Fact]
	public void Every_stored_class_comes_from_the_generated_context()
	{
		Assert.Same(AppJsonContext.Default, AppJson.Files.TypeInfoResolver);
		Assert.Same(AppJsonContext.Default, AppJson.Plain.TypeInfoResolver);
		Assert.Same(AppJsonContext.Default, AppJson.Indented.TypeInfoResolver);
		Assert.True(AppJson.Files.WriteIndented && AppJson.Files.PropertyNameCaseInsensitive);
		Assert.True(!AppJson.Plain.WriteIndented && !AppJson.Plain.PropertyNameCaseInsensitive);
		Assert.True(AppJson.Indented.WriteIndented && !AppJson.Indented.PropertyNameCaseInsensitive);
		foreach (JsonSerializerOptions options in new[] { AppJson.Files, AppJson.Plain, AppJson.Indented })
		{
			Assert.True(options.IsReadOnly);
			foreach (Type type in Closure())
			{
				JsonTypeInfo info = options.GetTypeInfo(type);
				Assert.True(ReferenceEquals(info.OriginatingResolver, AppJsonContext.Default), type + " is not described by AppJsonContext");
				// Kept by the options: asking again costs a lookup, not a new description.
				Assert.Same(info, options.GetTypeInfo(type));
			}
		}
		Assert.Same(AppJson.Files.GetTypeInfo(typeof(ProfileStore)), AppJson.File<ProfileStore>());
	}

	// The description itself, side by side: the same properties in the same order with the same rules, and the same
	// System.Text.Json converter doing the reading and writing.
	[Fact]
	public void The_generated_description_of_every_class_is_the_one_reflection_makes()
	{
		foreach (JsonSerializerOptions generated in new[] { AppJson.Files, AppJson.Plain, AppJson.Indented })
		{
			JsonSerializerOptions reflected = new JsonSerializerOptions
			{
				WriteIndented = generated.WriteIndented,
				PropertyNameCaseInsensitive = generated.PropertyNameCaseInsensitive,
				TypeInfoResolver = new DefaultJsonTypeInfoResolver()
			};
			reflected.MakeReadOnly();
			foreach (Type type in Closure())
			{
				Assert.Equal(Describe(reflected.GetTypeInfo(type)), Describe(generated.GetTypeInfo(type)));
			}
		}
		// The check can tell: a property more or less shows.
		Assert.NotEqual(Describe(AppJson.Plain.GetTypeInfo(typeof(BaseKey))), Describe(AppJson.Plain.GetTypeInfo(typeof(MacroStep))));
		Assert.Contains("IsEvent Boolean get=True set=False", Describe(AppJson.Plain.GetTypeInfo(typeof(MacroStep))));
	}

	private static string Describe(JsonTypeInfo info)
	{
		StringBuilder sb = new StringBuilder();
		sb.Append(info.Kind).Append(" by ").Append(info.Converter.GetType()).Append(" create=").Append(info.CreateObject != null)
			.Append(" numbers=").Append(info.NumberHandling).Append(" unmapped=").Append(info.UnmappedMemberHandling)
			.Append(" creation=").Append(info.PreferredPropertyObjectCreationHandling).Append(" polymorphism=").Append(info.PolymorphismOptions != null)
			.Append(" hooks=").Append(info.OnSerializing != null).Append(info.OnSerialized != null).Append(info.OnDeserializing != null).Append(info.OnDeserialized != null);
		foreach (JsonPropertyInfo p in info.Properties)
		{
			sb.Append("\n  ").Append(p.Name).Append(' ').Append(Short(p.PropertyType)).Append(" get=").Append(p.Get != null).Append(" set=").Append(p.Set != null)
				.Append(" condition=").Append(p.ShouldSerialize != null).Append(" extension=").Append(p.IsExtensionData).Append(" required=").Append(p.IsRequired)
				.Append(" order=").Append(p.Order).Append(" converter=").Append(p.CustomConverter?.GetType()).Append(" numbers=").Append(p.NumberHandling)
				.Append(" creation=").Append(p.ObjectCreationHandling);
		}
		return sb.ToString();
	}

	[Fact]
	public void The_data_files_read_and_write_the_same_both_ways()
	{
		List<string> problems = new List<string>();
		List<(string Path, Type Type)> files = DataFilesOnDisk();
		Assert.Contains(files, f => f.Type == typeof(ProfileStore));
		Assert.Contains(files, f => f.Type == typeof(List<GameRule>));
		Assert.Contains(files, f => f.Type == typeof(AppSettings));
		foreach ((string path, Type type) in files)
		{
			string text = File.ReadAllText(path);
			string old = Same(type, text, path, problems, crossed: true);
			Assert.False(old.StartsWith("read throws"), path + ": " + Cut(old, 0));
			if (type != typeof(ProfileStore))
			{
				continue;
			}
			// A profile and a macro on their own, as they are copied, imported and exported.
			using JsonDocument doc = JsonDocument.Parse(text);
			foreach ((string list, Type item) in new[] { ("Mouse", typeof(MouseProfile)), ("Macros", typeof(Macro)) })
			{
				if (doc.RootElement.TryGetProperty(list, out JsonElement items) && items.ValueKind == JsonValueKind.Array)
				{
					foreach (JsonElement one in items.EnumerateArray())
					{
						Same(item, one.GetRawText(), path + " " + list, problems, crossed: true);
					}
				}
			}
		}
		None(problems, files.Count);
	}

	[Fact]
	public void Cfg_reads_and_writes_the_data_files_as_before()
	{
		string dir = Path.Combine(Path.GetTempPath(), "litesynapse-json-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
		try
		{
			int n = 0;
			foreach ((string path, Type type) in DataFilesOnDisk())
			{
				string copy = Path.Combine(dir, "f" + n++ + ".json");
				File.Copy(path, copy);
				Call(nameof(CfgRoundTrip), type, copy, path);
			}
			foreach (Type type in Roots.Where((Type t) => t.GetConstructor(Type.EmptyTypes) != null))
			{
				foreach ((string what, object value) in Samples(type))
				{
					string file = Path.Combine(dir, "s" + n++ + ".json");
					File.WriteAllBytes(file, Write(type, value, "files", old: true));
					Call(nameof(CfgRoundTrip), type, file, Short(type) + ", " + what);
				}
			}
		}
		finally
		{
			Directory.Delete(dir, recursive: true);
		}
	}

	// Cfg.Load gives what the old code read from the file, and Cfg.Save writes the bytes the old code wrote.
	private static void CfgRoundTrip<T>(string file, string what) where T : new()
	{
		T old = JsonSerializer.Deserialize<T>(File.ReadAllText(file), OldFiles);
		if (old == null)
		{
			old = new T();
		}
		byte[] before = File.ReadAllBytes(file);
		T now = Cfg.Load<T>(file);
		Assert.True(Dump(old) == Dump(now), what + ": Cfg.Load read something else");
		Assert.True(before.AsSpan().SequenceEqual(File.ReadAllBytes(file)), what + ": Cfg.Load changed the file");
		byte[] expected;
		using (MemoryStream stream = new MemoryStream())
		{
			JsonSerializer.Serialize(stream, old, OldFiles);
			expected = stream.ToArray();
		}
		Cfg.Save(file, now);
		byte[] written = File.ReadAllBytes(file);
		Assert.True(expected.AsSpan().SequenceEqual(written), what + ": Cfg.Save wrote other bytes (" + written.Length + " for " + expected.Length + ")");
		// No byte order mark, two spaces, this system's line ends: what the files have always had.
		if (written.Length > 2)
		{
			Assert.False(written[0] == 0xEF && written[1] == 0xBB);
		}
		string text = Encoding.UTF8.GetString(written);
		if (text.Contains('\n'))
		{
			Assert.Contains(Environment.NewLine + "  ", text);
			Assert.Equal(text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine), text);
		}
		File.Delete(file + ".bak");
	}

	[Fact]
	public void Objects_with_everything_set_are_written_and_read_the_same_both_ways()
	{
		List<string> problems = new List<string>();
		int cases = 0;
		foreach (Type type in Roots)
		{
			foreach ((string what, object value) in Samples(type))
			{
				foreach (string way in Ways)
				{
					cases++;
					byte[] old = Write(type, value, way, old: true);
					byte[] now = Write(type, value, way, old: false);
					if (!old.AsSpan().SequenceEqual(now))
					{
						Check(Encoding.UTF8.GetString(old), Encoding.UTF8.GetString(now), "written", type, way, what, "", problems);
					}
					// And what was written reads back the same, in every way.
					Same(type, Encoding.UTF8.GetString(old), what + ", read back", problems, crossed: true);
				}
			}
		}
		None(problems, cases);
		// Everything really is in there: the fuller sample of each class is longer, and a profile store reaches a macro step.
		Assert.Contains("\"DelayMs\"", FullText(typeof(ProfileStore)));
		Assert.Contains("\"Zones\"", FullText(typeof(ProfileStore)));
	}

	// Every name a class has (also the ones that are not stored: private, static, [JsonIgnore], without a setter, the
	// extension dictionary itself) as a property in the file, in three spellings, with a value of every kind.
	[Fact]
	public void A_file_that_names_any_member_of_a_class_reads_the_same_both_ways()
	{
		List<string> problems = new List<string>();
		int cases = 0;
		foreach (Type type in Closure().Where(IsOurs))
		{
			BindingFlags every = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
			List<string> names = type.GetProperties(every).Select((PropertyInfo p) => p.Name).Concat(type.GetFields(every).Select((FieldInfo f) => f.Name))
				.Where((string name) => !name.Contains('<')).Distinct().ToList();
			names.Add("NoSuchProperty");
			names.Add("");
			foreach (string value in new[] { "null", "0", "7", "true", "\"7\"", "\"text\"", "[]", "[1]", "{}", "{\"a\":1}", "[\"a\"]", "{\"a\":{\"Sc\":1}}" })
			{
				foreach (Func<string, string> spell in new Func<string, string>[] { (string s) => s, (string s) => s.ToUpperInvariant(), (string s) => s.ToLowerInvariant() })
				{
					// One at a time, so that one bad value does not hide the rest; then all in one object.
					foreach (string name in names)
					{
						cases++;
						Same(type, "{" + JsonSerializer.Serialize(spell(name)) + ":" + value + "}", "member " + name, problems);
					}
					cases++;
					Same(type, "{" + string.Join(",", names.Select((string name) => JsonSerializer.Serialize(spell(name)) + ":" + value)) + "}", "all members", problems);
				}
			}
		}
		None(problems, cases);
	}

	// A full file of each class with one value at a time replaced by a value of every other kind, with its names in
	// another case, cut short anywhere, and with what JSON does not allow.
	[Fact]
	public void A_changed_or_broken_file_reads_the_same_or_fails_the_same_both_ways()
	{
		List<string> problems = new List<string>();
		int cases = 0;
		foreach (Type type in Roots)
		{
			string full = FullText(type);
			foreach (string text in Changed(full))
			{
				cases++;
				Same(type, text, "changed", problems);
			}
		}
		None(problems, cases);
		Assert.True(cases > 3000, "only " + cases + " cases");
	}

	private static readonly string[] Replacements = { "null", "0", "-7", "2.5", "\"7\"", "\"\"", "true", "[]", "{}", "[1]", "{\"a\":1}" };

	private static IEnumerable<string> Changed(string json)
	{
		JsonNode root = JsonNode.Parse(json);
		List<object[]> paths = new List<object[]>();
		Walk(root, new List<object>(), paths);
		foreach (object[] path in paths)
		{
			foreach (string with in Replacements)
			{
				if (path.Length == 0)
				{
					yield return with;
					continue;
				}
				JsonNode copy = root.DeepClone();
				JsonNode parent = copy;
				for (int i = 0; i < path.Length - 1; i++)
				{
					parent = path[i] is string name ? parent[name] : parent[(int)path[i]];
				}
				if (path[^1] is string last)
				{
					parent[last] = JsonNode.Parse(with);
				}
				else
				{
					parent[(int)path[^1]] = JsonNode.Parse(with);
				}
				yield return copy.ToJsonString();
			}
		}
		yield return Renamed(root, (string s) => s.ToUpperInvariant()).ToJsonString();
		yield return Renamed(root, (string s) => s.ToLowerInvariant()).ToJsonString();
		yield return Renamed(root, (string s) => s + " ").ToJsonString();
		yield return Renamed(root, (string s) => string.Concat(s.Select((char c) => "\\u" + ((int)c).ToString("x4")))).ToJsonString().Replace("\\\\u", "\\u");
		string indented = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
		yield return indented;
		yield return indented.Replace("\n", "\r\n");
		yield return "\ufeff" + json;
		yield return " \t\r\n" + json + " \t\r\n";
		yield return json + json;
		yield return json + "x";
		yield return "// comment\n" + json;
		yield return json + " // comment";
		yield return "/* comment */" + json;
		yield return indented.Replace(":", ": /* comment */");
		if (json.Length > 2)
		{
			// A comma too many before the last bracket, and after each value.
			yield return json.Substring(0, json.Length - 1) + "," + json.Substring(json.Length - 1);
			yield return indented.Replace("\n", ",\n");
		}
		yield return json.Replace('"', '\'');
		yield return json.Replace("true", "True");
		yield return json.Replace("null", "undefined");
		yield return json.Replace("\"", "\\\"");
		int step = Math.Max(1, json.Length / 150);
		for (int cut = 0; cut < json.Length; cut += step)
		{
			yield return json.Substring(0, cut);
			yield return json.Substring(cut);
		}
	}

	private static void Walk(JsonNode node, List<object> path, List<object[]> paths)
	{
		paths.Add(path.ToArray());
		if (node is JsonObject o)
		{
			foreach (KeyValuePair<string, JsonNode> p in o.ToList())
			{
				path.Add(p.Key);
				Walk(p.Value, path, paths);
				path.RemoveAt(path.Count - 1);
			}
		}
		else if (node is JsonArray a)
		{
			for (int i = 0; i < a.Count; i++)
			{
				path.Add(i);
				Walk(a[i], path, paths);
				path.RemoveAt(path.Count - 1);
			}
		}
	}

	private static JsonNode Renamed(JsonNode node, Func<string, string> rename)
	{
		if (node is JsonObject o)
		{
			JsonObject copy = new JsonObject();
			foreach (KeyValuePair<string, JsonNode> p in o)
			{
				copy[rename(p.Key)] = Renamed(p.Value, rename);
			}
			return copy;
		}
		if (node is JsonArray a)
		{
			return new JsonArray(a.Select((JsonNode item) => Renamed(item, rename)).ToArray());
		}
		return node?.DeepClone();
	}

	private static (Type Type, string[] Texts)[] OddTexts()
	{
		return new (Type Type, string[] Texts)[]
		{
			(typeof(List<int>), new[]
			{
				"[]", "[1,2,3]", " [ 1 , 2 ] ", "[1, 2.0, 3]", "[1e2]", "[1E+2]", "[1e-2]", "[-0]", "[0.0]", "[2147483647]", "[2147483648]", "[-2147483648]",
				"[-2147483649]", "[\"5\"]", "[null]", "[true]", "[01]", "[1.5]", "[+1]", "[0x10]", "[1,]", "[,]", "[1 2]", "[NaN]", "[1", "1]", "{}", "{\"a\":1}",
				"null", "", " ", "0", "\"\"", "[[1]]", "[1,[2]]", "[99999999999999999999]", "[1.0e0]", "[10e-1]", "[5E0]", "[\"\"]", "[{}]", "[1]\u0000", "[1]]"
			}),
			(typeof(UiPrefs), new[]
			{
				"{}", "null", "[]", "\"x\"", "5", "true", "{\"Width\":1300,\"Height\":900}", "{\"width\":1300}", "{\"WIDTH\":1300}", "{\"Width\":1300,\"Width\":1400}",
				"{\"Width\":1300,\"width\":1400,\"WIDTH\":1500}", "{\"Width\":\"1300\"}", "{\"Width\":1300.0}", "{\"Width\":1.3e3}", "{\"Width\":null}", "{\"Width\":true}",
				"{\"Width\":[]}", "{\"Width\":{}}", "{\"Width\":99999999999}", "{\"CloseOnGame\":false}", "{\"CloseOnGame\":\"false\"}", "{\"CloseOnGame\":0}",
				"{\"CloseOnGame\":null}", "{\"CloseOnGame\":False}", "{\"Maximized\":true,\"Theme\":\"dark\",\"Later\":{\"a\":[1,2,{\"b\":null}]}}",
				"{\"ExtraData\":{\"a\":1}}", "{\"ExtraData\":null}", "{\"ExtraData\":5,\"extradata\":6}", "{\"Theme\":1,\"Theme\":2}", "{\"Theme\":1,\"theme\":2}",
				"{\"Wid\\u0074h\":1300}", "{\"\":1}", "{\"FilePath\":\"x\"}", "{\"DefaultWidth\":5,\"MinWidth\":6}", "{\"Width\":1300,}", "{,}", "{\"Width\"}", "{\"Width\":}",
				"{Width:1300}", "{'Width':1300}", "{\"Width\":1300}}", "{\"Width\":1300}{\"Width\":1400}", "{\"Width\":1300 /* wide */}", "{\"Width\":1300} // wide",
				"{\"a\":\"\\ud83d\\ude00\",\"b\":\"\ud83d\ude00\",\"c\":\"\\ud800\",\"d\":\"\\u0000\",\"e\":\"<>&'+\\/\",\"\u00e9\":\"\u00e9\",\"\\u00e9\":1}",
				"{\"a\":\"\\x\"}", "{\"a\":\"line\nbreak\"}", "{\"a\":\"tab\tin\"}", "{\"Width\" : 1300 , \"Height\" :\r\n\t900 }"
			}),
			(typeof(Dictionary<string, PerfLedger.Entry>), new[]
			{
				"{}", "null", "[]", "{\"a\":null}", "{\"a\":{}}", "{\"a\":{\"On\":true,\"At\":\"2025-01-02T03:04:05Z\"}}", "{\"a\":{\"At\":\"2025-01-02T03:04:05.1234567Z\"}}",
				"{\"a\":{\"At\":\"2025-01-02T03:04:05.12345678901Z\"}}", "{\"a\":{\"At\":\"2025-01-02T03:04:05+02:00\"}}", "{\"a\":{\"At\":\"2025-01-02T03:04:05-11:30\"}}",
				"{\"a\":{\"At\":\"2025-01-02\"}}", "{\"a\":{\"At\":\"2025-01-02T03:04:05\"}}", "{\"a\":{\"At\":\"2025-01-02T03:04\"}}", "{\"a\":{\"At\":\"2025-01-02 03:04:05\"}}",
				"{\"a\":{\"At\":\"01/02/2025\"}}", "{\"a\":{\"At\":\"\"}}", "{\"a\":{\"At\":null}}", "{\"a\":{\"At\":1735787045}}", "{\"a\":{\"At\":\"2025-02-30T00:00:00Z\"}}",
				"{\"a\":{\"At\":\"2025-01-02T03:04:05\\u005A\"}}", "{\"a\":{\"at\":\"2025-01-02T03:04:05Z\",\"on\":true}}", "{\"a\":{\"On\":true},\"a\":{\"On\":false}}",
				"{\"a\":{\"On\":true},\"A\":{\"On\":false}}", "{\"\":{\"On\":true}}", "{\"a\":{\"Before\":{}}}", "{\"a\":{\"Before\":null}}", "{\"a\":{\"Before\":{\"x\":null,\"y\":\"1\"}}}",
				"{\"a\":{\"Before\":{\"x\":1}}}", "{\"a\":{\"Before\":{\"x\":\"1\",\"x\":\"2\"}}}", "{\"a\":{\"Before\":[]}}", "{\"a\":{\"Other\":1,\"On\":true}}", "{\"a\":5}", "{\"a\":[]}",
				"{\"a\":{\"On\":1}}", "{\"k\\u00e9y <&>\":{\"On\":true}}"
			}),
			(typeof(Dictionary<string, BaseKey>), new[]
			{
				"{}", "null", "{\"Side1\":{\"Sc\":30,\"Ext\":false},\"Side2\":{\"Sc\":57,\"Ext\":true}}", "{\"Side1\":{\"sc\":30,\"ext\":true}}", "{\"Side1\":{\"Sc\":\"30\"}}",
				"{\"Side1\":null}", "{\"Side1\":{}}", "{\"Side1\":{\"Sc\":30,\"More\":1}}", "{\"Side1\":{\"Sc\":30},\"Side1\":{\"Sc\":31}}", "{\"Side1\":{\"Sc\":30},\"side1\":{\"Sc\":31}}",
				"{\"Side1\":[30]}", "{\"Side1\":30}", "[{\"Sc\":30}]"
			}),
			(typeof(AppSettings), new[]
			{
				"{}", "null", "{\"LiveWrite\":false,\"DefaultMouse\":null,\"Auto\":false}", "{\"LastGameProfile\":null}", "{\"LastGameProfile\":\"\"}", "{\"LastGameProfile\":\"CS2\"}",
				"{\"lastgameprofile\":\"CS2\",\"LASTGAMEPROFILE\":\"PEAK\"}", "{\"DefaultMouse\":5}", "{\"DefaultMouse\":[\"a\"]}", "{\"DefaultMouse\":\"a\\u0000b\\ud83d\"}",
				"{\"Auto\":true,\"Auto\":false}", "{\"Old\":1,\"LiveWrite\":true,\"Newer\":{\"x\":[1,2,3]},\"MacrosEverywhere\":true}", "{\"MacrosEverywhere\":null}"
			}),
			(typeof(List<GameRule>), new[]
			{
				"[]", "null", "{}", "[null]", "[{}]", "[{\"Profile\":\"CS2\",\"Exes\":[\"cs2.exe\"]}]", "[{\"Profile\":\"CS2\",\"Exes\":null,\"KeyboardProfile\":null}]",
				"[{\"Exes\":[null,\"\",\"a.exe\",\"A.EXE\"]}]", "[{\"Exes\":[1]}]", "[{\"Exes\":\"cs2.exe\"}]", "[{\"Exes\":{}}]", "[{\"HasAntiCheat\":true},{\"HasAntiCheat\":false},{\"hasanticheat\":true}]",
				"[{\"HasAntiCheat\":\"true\"}]", "[{\"PathContains\":\"\"},{\"PathContains\":null},{\"PathContains\":\"steam\\\\common\"}]", "[{\"Later\":true,\"Exes\":[\"a.exe\"],\"Exes\":[\"b.exe\"]}]",
				"[{\"Profile\":\"a\"},]", "[{\"Profile\":\"a\"} {\"Profile\":\"b\"}]", "[[{\"Profile\":\"a\"}]]", "[{\"Profile\":\"a\"},5]"
			}),
			(typeof(Macro), new[]
			{
				"{}", "null", "{\"Name\":\"m\",\"Steps\":[]}", "{\"Name\":\"m\",\"Steps\":null}", "{\"Name\":\"m\",\"Steps\":[null]}", "{\"Name\":\"m\",\"Steps\":[{}]}",
				"{\"Name\":\"m\",\"Steps\":[{\"Vk\":65,\"Down\":true,\"DelayMs\":10},{\"Vk\":65,\"Down\":false,\"DelayMs\":0,\"IsEvent\":true}]}", "{\"Steps\":[{\"IsEvent\":false,\"Vk\":65}]}",
				"{\"Steps\":[{\"IsEvent\":\"no\"}]}", "{\"Steps\":[{\"IsEvent\":null}]}", "{\"Steps\":[{\"isevent\":5}]}", "{\"SkippedSteps\":3}", "{\"SkippedSteps\":\"x\"}", "{\"skippedsteps\":3}",
				"{\"SkippedNote\":\"n\"}", "{\"Steps\":[{\"Mouse\":1,\"Down\":true},{\"Mouse\":6}]}", "{\"Steps\":[{\"Vk\":65,\"Unknown\":1}]}", "{\"Steps\":[{\"Vk\":65.0}]}", "{\"Steps\":[{\"Vk\":\"65\"}]}",
				"{\"Steps\":{\"Vk\":65}}", "{\"Name\":\"<script>alert('x')</script> & more + \u00e9\u65e5\u672c \ud83d\ude00\"}", "{\"Name\":\"" + new string('n', 5000) + "\"}"
			}),
			(typeof(MouseProfile), new[]
			{
				"{}", "null", "{\"Name\":\"p\"}", "{\"Name\":null,\"DpiStages\":null,\"Buttons\":null,\"Lighting\":null}", "{\"Buttons\":{\"Side1\":{\"Key\":\"KEY_1\",\"Mods\":[]}}}",
				"{\"Buttons\":{\"Side1\":{\"Key\":\"KEY_1\"},\"side1\":{\"Key\":\"KEY_2\"},\"Side1\":{\"Key\":\"KEY_3\"}}}", "{\"Buttons\":{\"Side1\":null}}", "{\"Buttons\":{\"Side1\":{\"Mods\":null}}}",
				"{\"Buttons\":{\"Side1\":{\"Mods\":[\"KEY_LEFTCTRL\",null,5]}}}", "{\"Buttons\":{\"Side1\":{\"Key\":\"MACRO:Jump throw\",\"Mods\":[],\"Turbo\":25}}}", "{\"Buttons\":[]}",
				"{\"DpiStages\":[400,800,1600],\"DpiActive\":2,\"Dpi\":800,\"PollingRate\":8000}", "{\"DpiStages\":[400,\"800\"]}", "{\"DpiStages\":[400.5]}", "{\"ClickSwap\":false}", "{\"clickswap\":false}",
				"{\"Lighting\":{}}", "{\"Lighting\":{\"Effect\":\"static\",\"Color\":\"#FF0000\",\"Brightness\":50,\"LastBrightness\":0}}", "{\"Lighting\":{\"LastBrightness\":40,\"Zones\":null}}",
				"{\"Lighting\":{\"Zones\":{}}}", "{\"Lighting\":{\"Zones\":{\"logo\":{\"Effect\":\"off\"},\"scroll\":null,\"side\":{\"Zones\":{\"logo\":{\"Speed\":2}}}}}}", "{\"Lighting\":[]}", "{\"Lighting\":\"static\"}",
				"{\"Lift\":2,\"Lighting\":{\"Speed\":3,\"Zones\":{\"logo\":{\"Wave\":true}}},\"Buttons\":{\"Left\":{\"Key\":\"KEY_A\",\"Hold\":{\"Ms\":200}}}}"
			}),
			(typeof(ProfileStore), new[]
			{
				"{}", "null", "{\"Mouse\":null,\"Macros\":null}", "{\"Mouse\":[null],\"Macros\":[null]}", "{\"Mouse\":[{\"Name\":\"a\"},{\"Name\":\"a\"}],\"MigrationVersion\":3}",
				"{\"MigrationVersion\":\"3\"}", "{\"MigrationVersion\":3.0}", "{\"migrationversion\":2,\"MIGRATIONVERSION\":4}", "{\"Mouse\":{},\"Macros\":[]}", "{\"Mouse\":[],\"Mouse\":[{\"Name\":\"b\"}]}",
				"{\"Version\":\"1.2.99\",\"Mouse\":[{\"Name\":\"a\",\"Later\":[1,2]}],\"Tablets\":[{\"Name\":\"t\"}],\"Macros\":[{\"Name\":\"m\",\"Steps\":[{\"Vk\":65,\"Down\":true,\"Hold\":3}],\"Loop\":true}]}"
			})
		};
	}

	[Fact]
	public void An_odd_text_reads_the_same_or_fails_the_same_both_ways()
	{
		List<string> problems = new List<string>();
		int cases = 0;
		foreach ((Type type, string[] texts) in OddTexts())
		{
			foreach (string text in texts)
			{
				cases++;
				Same(type, text, "odd text", problems, crossed: true);
			}
		}
		None(problems, cases);
	}

	// Deeper than System.Text.Json reads (64 levels): lighting zones inside zones, and lists inside a field of a later version.
	[Fact]
	public void A_file_that_is_too_deep_fails_the_same_both_ways()
	{
		List<string> problems = new List<string>();
		foreach (int depth in new[] { 10, 25, 40, 60, 70, 80 })
		{
			string zones = string.Concat(Enumerable.Repeat("{\"Zones\":{\"logo\":", depth)) + "{}" + string.Concat(Enumerable.Repeat("}}", depth));
			string lists = "{\"Later\":" + new string('[', depth) + new string(']', depth) + "}";
			string old = Same(typeof(MouseLightingSettings), zones, "zones " + depth, problems, crossed: true);
			Assert.Equal(depth > 32, old.StartsWith("read throws System.Text.Json.JsonException"));
			old = Same(typeof(UiPrefs), lists, "lists " + depth, problems, crossed: true);
			Assert.Equal(depth > 64, old.StartsWith("read throws System.Text.Json.JsonException"));
		}
		None(problems, 12);
	}

	// The comparison itself: it sees a property that is read one way and not the other, and one that is written one way
	// and not the other.
	[Fact]
	public void The_comparison_tells_two_ways_apart()
	{
		List<string> problems = new List<string>();
		Check(Outcome(typeof(UiPrefs), "{\"WIDTH\":1300}", "files", true, true), Outcome(typeof(UiPrefs), "{\"WIDTH\":1300}", "plain", false, false), "", typeof(UiPrefs), "", "", "", problems);
		Assert.Single(problems);
		Assert.Contains("Width", Outcome(typeof(UiPrefs), "{\"WIDTH\":1300}", "files", false, false).Split("written")[0]);
		Assert.Contains("Int32 1300", Outcome(typeof(UiPrefs), "{\"WIDTH\":1300}", "files", false, false).Split("written")[0]);
		Assert.Contains("Int32 1180", Outcome(typeof(UiPrefs), "{\"WIDTH\":1300}", "plain", false, false).Split("written")[0]);
		Assert.NotEqual(Outcome(typeof(UiPrefs), "{}", "plain", false, false), Outcome(typeof(UiPrefs), "{}", "indented", false, false));
		Assert.NotEqual(Dump(new MacroStep { Vk = 1 }), Dump(new MacroStep { Vk = 2 }));
		Assert.NotEqual(Dump(new Macro { SkippedSteps = 1 }), Dump(new Macro()));
		Assert.NotEqual(Dump(new Dictionary<string, int>()), Dump(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)));
	}

	private sealed class NotListed
	{
		public int Value { get; set; }
	}

	// A class that is missing from AppJsonContext is a mistake in the program. It must not pass for a damaged file,
	// which Cfg.Load sets aside and replaces by an empty one.
	[Fact]
	public void A_class_the_context_does_not_list_fails_loudly_and_the_file_stays()
	{
		string dir = Path.Combine(Path.GetTempPath(), "litesynapse-json-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
		try
		{
			string file = Path.Combine(dir, "x.json");
			File.WriteAllText(file, "{\"Value\":5}");
			Assert.Throws<NotSupportedException>(() => Cfg.Load<NotListed>(file));
			Assert.Throws<NotSupportedException>(() => Cfg.Save(file, new NotListed { Value = 6 }));
			Assert.Equal("{\"Value\":5}", File.ReadAllText(file));
			Assert.Equal(new[] { file }, Directory.GetFiles(dir));
			Assert.Throws<NotSupportedException>(() => JsonSerializer.Serialize(new NotListed(), AppJson.Plain));
			Assert.Throws<NotSupportedException>(() => JsonSerializer.Deserialize<NotListed>("{}", AppJson.Plain));
		}
		finally
		{
			Directory.Delete(dir, recursive: true);
		}
	}

	// A file Cfg.Load cannot read is still set aside, and the copy from the save before it is still used.
	[Fact]
	public void A_damaged_file_is_still_set_aside_and_the_copy_before_it_used()
	{
		string dir = Path.Combine(Path.GetTempPath(), "litesynapse-json-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
		try
		{
			string file = Path.Combine(dir, "ui.json");
			Cfg.Save(file, new UiPrefs { Width = 1300 });
			Cfg.Save(file, new UiPrefs { Width = 1400 });
			File.WriteAllText(file, "{\"Width\":\"wide\"}");
			Assert.Equal(1300, Cfg.Load<UiPrefs>(file).Width);
			Assert.Single(Directory.GetFiles(dir, "ui.json.corrupt-*"));
			File.Delete(file + ".bak");
			File.WriteAllText(file, "{\"Width\":1500,}");
			Assert.Equal(UiPrefs.DefaultWidth, Cfg.Load<UiPrefs>(file).Width);
			File.WriteAllText(file, "null");
			Assert.Equal(UiPrefs.DefaultWidth, Cfg.Load<UiPrefs>(file).Width);
		}
		finally
		{
			Directory.Delete(dir, recursive: true);
		}
	}

	// ---- the other places that read or write JSON ----

	private static IEnumerable<T> SamplesOf<T>()
	{
		foreach ((string _, object value) in Samples(typeof(T)))
		{
			if (value != null)
			{
				yield return (T)value;
			}
		}
		string profiles = Path.Combine(RepoDir(), "installer", "seed-data", "profiles.json");
		ProfileStore store = JsonSerializer.Deserialize<ProfileStore>(File.ReadAllText(profiles), OldFiles);
		foreach (T item in store.Mouse.OfType<T>().Concat(store.Macros.OfType<T>()).Concat(store.Mouse.Select((MouseProfile m) => m.Lighting).OfType<T>()))
		{
			yield return item;
		}
	}

	[Fact]
	public void A_copy_of_a_profile_is_the_copy_it_was_before()
	{
		int n = 0;
		foreach (MouseProfile p in SamplesOf<MouseProfile>())
		{
			n++;
			Assert.Equal(Dump(JsonSerializer.Deserialize<MouseProfile>(JsonSerializer.Serialize(p))), Dump(ProfileOps.Clone(p)));
			// The copy the profile menu makes (MainForm.DuplicateProfile), with the settings it uses now and before.
			JsonSerializerOptions before = new JsonSerializerOptions();
			Assert.Equal(Dump(JsonSerializer.Deserialize<MouseProfile>(JsonSerializer.Serialize(p, before), before)),
				Dump(JsonSerializer.Deserialize<MouseProfile>(JsonSerializer.Serialize(p, AppJson.Plain), AppJson.Plain)));
		}
		foreach (MouseLightingSettings l in SamplesOf<MouseLightingSettings>())
		{
			n++;
			Assert.Equal(Dump(JsonSerializer.Deserialize<MouseLightingSettings>(JsonSerializer.Serialize(l))), Dump(ProfileOps.Clone(l)));
		}
		Assert.True(n > 12, "only " + n + " samples");
		Assert.Null(ProfileOps.Clone<MouseProfile>(null));
	}

	// MainForm.ExportProfile hands the profile over as an object.
	[Fact]
	public void An_exported_profile_is_the_file_it_was_before()
	{
		foreach (MouseProfile profile in SamplesOf<MouseProfile>())
		{
			object p = profile;
			string before = JsonSerializer.Serialize(p, new JsonSerializerOptions
			{
				WriteIndented = true
			});
			string now = JsonSerializer.Serialize(p, new JsonSerializerOptions
			{
				WriteIndented = true,
				TypeInfoResolver = AppJsonContext.Default
			});
			Assert.Equal(before, now);
			Assert.Contains(Environment.NewLine + "  \"Name\": ", now);
		}
	}

	[Fact]
	public void An_exported_macro_is_the_file_it_was_before_and_reads_back_the_same()
	{
		int n = 0;
		foreach (Macro m in SamplesOf<Macro>())
		{
			n++;
			string before = JsonSerializer.Serialize(new Macro { Name = m.Name, Steps = m.Steps }, OldIndented);
			string now = MacroEdit.ToJson(m);
			Assert.Equal(before, now);
			foreach (string text in new[] { now, JsonSerializer.Serialize(m), now.ToLowerInvariant(), now.Replace("\"Steps\"", "\"Steps\": null, \"Later\"") })
			{
				Assert.Equal(MacroFromJsonBefore(text), MacroFromJsonNow(text));
			}
		}
		Assert.True(n > 5, "only " + n + " samples");
		foreach (string text in new[] { null, "", "null", "[]", "{", "{}", "{\"Name\":\"m\"}", "{\"Name\":\"m\",\"Steps\":5}", "{\"Name\":\"m\",\"Steps\":[{\"Vk\":\"A\"}]}",
			"{\"Name\":\"m\",\"Steps\":[],}", "{\"name\":\"m\",\"steps\":[]}", "{\"Name\":\"m\",\"Steps\":[{\"Vk\":65,\"Down\":true,\"IsEvent\":5}]}" })
		{
			Assert.Equal(MacroFromJsonBefore(text), MacroFromJsonNow(text));
		}
	}

	private static string MacroFromJsonNow(string json)
	{
		try
		{
			return Dump(MacroEdit.FromJson(json));
		}
		catch (InvalidDataException ex)
		{
			return "not a macro: " + ex.Message;
		}
	}

	// MacroEdit.FromJson as it was, up to what it does with the macro it read.
	private static string MacroFromJsonBefore(string json)
	{
		Macro m;
		try
		{
			m = JsonSerializer.Deserialize<Macro>(json ?? "");
		}
		catch (JsonException ex)
		{
			return "not a macro: Not a LiteSynapse macro file: " + ex.Message;
		}
		try
		{
			return Dump(MacroEdit.FromJson(JsonSerializer.Serialize(m)));
		}
		catch (InvalidDataException ex)
		{
			return "not a macro: " + ex.Message;
		}
	}

	[Fact]
	public void The_performance_ledger_reads_and_writes_its_file_as_before()
	{
		string dir = Path.Combine(Path.GetTempPath(), "litesynapse-json-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
		try
		{
			string file = Path.Combine(dir, "perf-applied.json");
			List<string> texts = Samples(typeof(Dictionary<string, PerfLedger.Entry>)).Select(s => Encoding.UTF8.GetString(Write(typeof(Dictionary<string, PerfLedger.Entry>), s.Value, "files", old: true))).ToList();
			texts.Add("{\"a\":{\"On\":true,\"At\":\"2025-01-02T03:04:05Z\",\"Before\":{\"Start\":\"2\",\"Gone\":null}},\"C <\\u00e9>\":{\"On\":false,\"At\":\"2025-01-02T03:04:05.5+01:00\"},\"b\":{\"on\":true,\"Later\":1}}");
			foreach (string text in texts)
			{
				File.WriteAllText(file, text);
				// As PerfLedger.Load and Save did it: read without settings, kept without regard to case, written like a data file.
				Dictionary<string, PerfLedger.Entry> read = JsonSerializer.Deserialize<Dictionary<string, PerfLedger.Entry>>(text);
				Dictionary<string, PerfLedger.Entry> kept = new Dictionary<string, PerfLedger.Entry>(read ?? new Dictionary<string, PerfLedger.Entry>(), StringComparer.OrdinalIgnoreCase);
				PerfLedger ledger = PerfLedger.Load(file);
				foreach (string id in kept.Keys)
				{
					Assert.Equal(Dump(kept[id]), Dump(ledger.Get(id)));
				}
				using MemoryStream before = new MemoryStream();
				JsonSerializer.Serialize(before, kept, OldFiles);
				ledger.Save();
				Assert.True(before.ToArray().AsSpan().SequenceEqual(File.ReadAllBytes(file)), "the ledger wrote other bytes for " + text);
				File.Delete(file + ".bak");
			}
		}
		finally
		{
			Directory.Delete(dir, recursive: true);
		}
	}
}
