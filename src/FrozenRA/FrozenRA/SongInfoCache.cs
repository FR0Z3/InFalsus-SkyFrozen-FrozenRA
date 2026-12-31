using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace FrozenRA;

public static class SongInfoCache
{
	private sealed record Song(string Title, string Artist, string BaseName);

	private static Dictionary<string, Song> _songs = new Dictionary<string, Song>(StringComparer.Ordinal);

	public static void LoadCatalog()
	{
		string path = Path.Combine(AppearanceStore.Root, "catalog.json");
		if (!File.Exists(path))
		{
			return;
		}
		using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(path));
		Dictionary<string, Song> dictionary = new Dictionary<string, Song>(StringComparer.Ordinal);
		foreach (JsonElement item in jsonDocument.RootElement.GetProperty("songs").EnumerateArray())
		{
			string key = item.GetProperty("id").ToString();
			dictionary[key] = new Song(item.GetProperty("title").GetString(), item.GetProperty("artist").GetString(), item.GetProperty("base_name").GetString());
		}
		_songs = dictionary;
	}

	public static string GetBaseName(string id)
	{
		if (RuntimeGameData.Loaded)
		{
			return SongLocalization.BaseName(id, RuntimeGameData.GetBaseName(id));
		}
		Song value;
		return SongLocalization.BaseName(id, _songs.TryGetValue(id, out value) ? value.BaseName : id);
	}

	public static string GetName(string id)
	{
		if (RuntimeGameData.Loaded)
		{
			string language = AppearanceStore.Current?.State?.TitleLanguage;
			return SongLocalization.Title(id, RuntimeGameData.GetBaseName(id), RuntimeGameData.GetTitle(id, language == "en"), language);
		}
		Song value;
		return SongLocalization.Title(id, GetBaseName(id), _songs.TryGetValue(id, out value) ? value.Title : id);
	}

	public static string GetArtist(string id)
	{
		if (RuntimeGameData.Loaded)
		{
			string language = AppearanceStore.Current?.State?.TitleLanguage;
			return SongLocalization.Artist(id, RuntimeGameData.GetBaseName(id), RuntimeGameData.GetArtist(id, language == "en"), language);
		}
		Song value;
		return SongLocalization.Artist(id, GetBaseName(id), _songs.TryGetValue(id, out value) ? value.Artist : "");
	}
}
