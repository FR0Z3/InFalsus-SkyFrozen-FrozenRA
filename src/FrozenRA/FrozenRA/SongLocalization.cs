using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace FrozenRA;

public static class SongLocalization
{
	private sealed class Entry
	{
		public string Id { get; set; }

		public string Base_Name { get; set; }

		public Dictionary<string, string> Titles { get; set; } = new Dictionary<string, string>();

		public Dictionary<string, string> Artists { get; set; } = new Dictionary<string, string>();
	}

	private static readonly Dictionary<string, Entry> ById = new Dictionary<string, Entry>();

	private static readonly Dictionary<string, Entry> ByBase = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

	private static readonly object Gate = new object();

	private static string _root;

	private static void EnsureLoaded()
	{
		string root = AppearanceStore.Root;
		if (string.IsNullOrEmpty(root) || _root == root)
		{
			return;
		}
		lock (Gate)
		{
			if (_root == root)
			{
				return;
			}
			ById.Clear();
			ByBase.Clear();
			try
			{
				string path = Path.Combine(root, "song-localization.json");
				if (!File.Exists(path))
				{
					_root = root;
					return;
				}
				using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(path));
				foreach (JsonElement item in jsonDocument.RootElement.GetProperty("songs").EnumerateArray())
				{
					Entry entry = JsonSerializer.Deserialize<Entry>(item.GetRawText(), AppearanceStore.JsonOptions);
					if (!string.IsNullOrEmpty(entry?.Id) && !string.IsNullOrEmpty(entry.Base_Name))
					{
						ById[entry.Id] = entry;
						ByBase[entry.Base_Name] = entry;
					}
				}
				Plugin.Logger.LogInfo((object)("[Titles] 载入 " + ById.Count + " 首官方多语言曲名"));
			}
			catch (Exception ex)
			{
				Plugin.Logger.LogWarning((object)("[Titles] 曲名资料读取失败: " + ex.Message));
			}
			_root = root;
		}
	}

	private static Entry Find(string id, string baseName)
	{
		EnsureLoaded();
		if (id != null && ById.TryGetValue(id, out var value))
		{
			return value;
		}
		if (baseName == null || !ByBase.TryGetValue(baseName, out value))
		{
			return null;
		}
		return value;
	}

	private static string Localized(Dictionary<string, string> values, string fallback, string selectedLanguage = null)
	{
		string key = (((selectedLanguage ?? AppearanceStore.Current.State.TitleLanguage) == "en") ? "en" : "ja");
		if (values != null && values.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value))
		{
			return value;
		}
		return fallback;
	}

	public static string Title(string id, string baseName, string fallback)
	{
		if (RuntimeGameData.Loaded)
		{
			string language = AppearanceStore.Current?.State?.TitleLanguage;
			return RuntimeGameData.GetTitle(id, language == "en");
		}
		return Localized(Find(id, baseName)?.Titles, fallback);
	}

	public static string Artist(string id, string baseName, string fallback)
	{
		if (RuntimeGameData.Loaded)
		{
			string language = AppearanceStore.Current?.State?.TitleLanguage;
			return RuntimeGameData.GetArtist(id, language == "en");
		}
		return Localized(Find(id, baseName)?.Artists, fallback);
	}

	public static string Title(string id, string baseName, string fallback, string language)
	{
		if (RuntimeGameData.Loaded)
		{
			return RuntimeGameData.GetTitle(id, language == "en");
		}
		return Localized(Find(id, baseName)?.Titles, fallback, language);
	}

	public static string Artist(string id, string baseName, string fallback, string language)
	{
		if (RuntimeGameData.Loaded)
		{
			return RuntimeGameData.GetArtist(id, language == "en");
		}
		return Localized(Find(id, baseName)?.Artists, fallback, language);
	}

	public static string BaseName(string id, string fallback)
	{
		if (RuntimeGameData.Loaded)
		{
			return RuntimeGameData.GetBaseName(id);
		}
		return Find(id, null)?.Base_Name ?? fallback;
	}
}
