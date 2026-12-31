using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using ifapp.Game;
using ifapp.Game.Data;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace FrozenRA;

/// <summary>
/// Reads song/pack metadata and localized titles from the live game objects instead of
/// bundled JSON files. All reads happen on the Unity main thread.
/// </summary>
internal static class RuntimeGameData
{
	private sealed class SongEntry
	{
		public string Id;
		public string BaseName;
		public string EnglishTitle;
		public string JapaneseTitle;
		public string EnglishArtist;
		public string JapaneseArtist;
	}

	private sealed class PackEntry
	{
		public string Id;
		public string Slug;
		public Dictionary<string, string> Names;
		public List<string> SongIds;
		public string Artwork;
		public string CompletedArtwork;
		public string BackgroundArtwork;
		public PackArtworkFrame BackgroundFrame;
		public PackArtworkFrame CompletedFrame;
	}

	private static readonly object Gate = new object();
	private static Dictionary<string, SongEntry> _songs = new Dictionary<string, SongEntry>(StringComparer.Ordinal);
	private static List<PackEntry> _packs = new List<PackEntry>();
	private static bool _loaded;
	private static string _signature;

	internal static bool Loaded => Volatile.Read(ref _loaded);

	internal static string Signature => Volatile.Read(ref _signature);

	internal static void Reset()
	{
		lock (Gate)
		{
			_songs = new Dictionary<string, SongEntry>(StringComparer.Ordinal);
			_packs = new List<PackEntry>();
			_loaded = false;
			_signature = null;
		}
	}

	internal static void Refresh(DataAccess access, bool force = false)
	{
		if (access == null)
		{
			return;
		}
		SongData songData = access.SongData;
		PackData packData = access.PackData;
		DynamicStringMapping mapping = access.DynamicStringMapping;
		if ((UnityEngine.Object)(object)songData == (UnityEngine.Object)null || (UnityEngine.Object)(object)packData == (UnityEngine.Object)null || (UnityEngine.Object)(object)mapping == (UnityEngine.Object)null)
		{
			return;
		}
		Il2CppReferenceArray<SongInfo> allSongInfo = songData.allSongInfo;
		Il2CppReferenceArray<PackInfo> packInfo = packData.PackInfo;
		if (allSongInfo == null || packInfo == null)
		{
			return;
		}
		string signature = allSongInfo.Length + ":" + packInfo.Length + ":" + (mapping.songIdTitleTypeMapping?.Ids?.Count ?? 0) + ":" + (mapping.songIdArtistTypeMapping?.Ids?.Count ?? 0) + ":" + (mapping.packIdTypeMapping?.Ids?.Count ?? 0);
		if (!force && _loaded && signature == _signature)
		{
			return;
		}
		Dictionary<string, SongEntry> songs = new Dictionary<string, SongEntry>(StringComparer.Ordinal);
		Dictionary<string, (string en, string ja)> titleLookup = BuildTitleLookup(mapping.songIdTitleTypeMapping);
		Dictionary<string, (string en, string ja)> artistLookup = BuildTitleLookup(mapping.songIdArtistTypeMapping);
		for (int i = 0; i < allSongInfo.Length; i++)
		{
			SongInfo info = allSongInfo[i];
			if (info == null)
			{
				continue;
			}
			string id = info.Id.Value.ToString(CultureInfo.InvariantCulture);
			string baseName = info.BaseName ?? id;
			titleLookup.TryGetValue(id, out var title);
			artistLookup.TryGetValue(id, out var artist);
			songs[id] = new SongEntry
			{
				Id = id,
				BaseName = baseName,
				EnglishTitle = FirstNonEmpty(title.en, baseName),
				JapaneseTitle = FirstNonEmpty(title.ja, title.en, baseName),
				EnglishArtist = FirstNonEmpty(artist.en, ""),
				JapaneseArtist = FirstNonEmpty(artist.ja, artist.en, "")
			};
		}
		Dictionary<string, (string en, string ja, string zh)> packNames = BuildPackNameLookup(mapping.packIdTypeMapping);
		List<PackEntry> packs = new List<PackEntry>();
		for (int j = 0; j < packInfo.Length; j++)
		{
			PackInfo pack = packInfo[j];
			if (pack == null || pack.Id.Value == 0)
			{
				continue;
			}
			string packId = pack.Id.Value.ToString(CultureInfo.InvariantCulture);
			List<string> songIds = new List<string>();
			if (pack.SongIds != null)
			{
				for (int k = 0; k < pack.SongIds.Length; k++)
				{
					songIds.Add(pack.SongIds[k].Value.ToString(CultureInfo.InvariantCulture));
				}
			}
			packNames.TryGetValue(packId, out var names);
			Dictionary<string, string> localized = new Dictionary<string, string>(StringComparer.Ordinal);
			localized["en"] = Clean(FirstNonEmpty(names.en, pack.Slug ?? packId));
			localized["ja"] = Clean(FirstNonEmpty(names.ja, names.en, pack.Slug ?? packId));
			localized["zh"] = Clean(FirstNonEmpty(names.zh, names.en, pack.Slug ?? packId));
			bool hasCompleted = packId == "2" || packId == "3" || packId == "4" || packId == "5" || packId == "6";
			packs.Add(new PackEntry
			{
				Id = packId,
				Slug = pack.Slug ?? "",
				Names = localized,
				SongIds = songIds,
				Artwork = "appearance/builtin/packs/" + packId + ".png",
				CompletedArtwork = hasCompleted ? ("appearance/builtin/packs/" + packId + "-complete.png") : "",
				BackgroundArtwork = "appearance/builtin/packs/" + packId + "-full.png",
				BackgroundFrame = DefaultBackgroundFrame(packId),
				CompletedFrame = DefaultCompletedFrame(packId)
			});
		}
		lock (Gate)
		{
			_songs = songs;
			_packs = packs;
			_loaded = true;
			_signature = signature;
		}
	}

	private static Dictionary<string, (string en, string ja)> BuildTitleLookup(DynamicStringMapping.StringTypeMapping<SongId> map)
	{
		Dictionary<string, (string en, string ja)> dictionary = new Dictionary<string, (string en, string ja)>(StringComparer.Ordinal);
		if (map?.IdValues == null || map.Ids == null)
		{
			return dictionary;
		}
		int count = Math.Min(map.Ids.Count, map.IdValues.Count);
		for (int i = 0; i < count; i++)
		{
			DynamicStringMapping.TextMappingValues values = map.IdValues[i];
			dictionary[map.Ids[i].Value.ToString(CultureInfo.InvariantCulture)] = (FirstNonEmpty(values.English, values.Japanese, values.SimplifiedChinese, values.TraditionalChinese), FirstNonEmpty(values.Japanese, values.English, values.SimplifiedChinese, values.TraditionalChinese));
		}
		return dictionary;
	}

	private static Dictionary<string, (string en, string ja, string zh)> BuildPackNameLookup(DynamicStringMapping.StringTypeMapping<PackId> map)
	{
		Dictionary<string, (string en, string ja, string zh)> dictionary = new Dictionary<string, (string en, string ja, string zh)>(StringComparer.Ordinal);
		if (map?.IdValues == null || map.Ids == null)
		{
			return dictionary;
		}
		int count = Math.Min(map.Ids.Count, map.IdValues.Count);
		for (int i = 0; i < count; i++)
		{
			DynamicStringMapping.TextMappingValues values = map.IdValues[i];
			dictionary[map.Ids[i].Value.ToString(CultureInfo.InvariantCulture)] = (FirstNonEmpty(values.English, values.Japanese, values.SimplifiedChinese), FirstNonEmpty(values.Japanese, values.English, values.SimplifiedChinese), FirstNonEmpty(values.SimplifiedChinese, values.English, values.Japanese));
		}
		return dictionary;
	}

	private static string FirstNonEmpty(params string[] values)
	{
		for (int i = 0; i < values.Length; i++)
		{
			if (!string.IsNullOrEmpty(values[i]))
			{
				return values[i];
			}
		}
		return "";
	}

	private static string Clean(string value)
	{
		if (string.IsNullOrEmpty(value))
		{
			return "";
		}
		string text = value.Replace("\r", " ").Replace("\n", " ").Trim();
		while (text.Contains("  "))
		{
			text = text.Replace("  ", " ");
		}
		return text;
	}

	private static PackArtworkFrame DefaultBackgroundFrame(string packId)
	{
		return packId switch
		{
			"1" => new PackArtworkFrame(12, 12, 76, 76, 50, 65, 2),
			"2" => new PackArtworkFrame(12, 12, 76, 76, 85, 100, 2),
			"3" => new PackArtworkFrame(12, 12, 76, 76, 60, 28, 2),
			"4" => new PackArtworkFrame(12, 12, 76, 76, 45, 0, 2),
			"5" => new PackArtworkFrame(12, 12, 76, 76, 73, 18, 2),
			"6" => new PackArtworkFrame(12, 12, 76, 76, 50, 0, 2),
			"7" => new PackArtworkFrame(12, 12, 76, 76, 50, 92, 2),
			"8" => new PackArtworkFrame(12, 12, 76, 76, 50, 48, 2),
			"9" => new PackArtworkFrame(12, 12, 76, 76, 50, 48, 2),
			_ => new PackArtworkFrame(12, 12, 76, 76, 50, 50, 2)
		};
	}

	private static PackArtworkFrame DefaultCompletedFrame(string packId)
	{
		return packId switch
		{
			"2" => new PackArtworkFrame(12, 12, 76, 76, 43, 45, 2),
			"3" => new PackArtworkFrame(12, 12, 76, 76, 55, 0, 2),
			"4" => new PackArtworkFrame(12, 12, 76, 76, 40, 60, 2),
			"5" => new PackArtworkFrame(12, 12, 76, 76, 50, 28, 2),
			"6" => new PackArtworkFrame(12, 12, 76, 76, 40, 0, 2),
			_ => null
		};
	}

	internal static string GetBaseName(string id)
	{
		SongEntry entry;
		lock (Gate)
		{
			_songs.TryGetValue(id, out entry);
		}
		return entry?.BaseName ?? id;
	}

	internal static string GetTitle(string id, bool english)
	{
		SongEntry entry;
		lock (Gate)
		{
			_songs.TryGetValue(id, out entry);
		}
		if (entry == null)
		{
			return id;
		}
		return english ? entry.EnglishTitle : entry.JapaneseTitle;
	}

	internal static string GetArtist(string id, bool english)
	{
		SongEntry entry;
		lock (Gate)
		{
			_songs.TryGetValue(id, out entry);
		}
		if (entry == null)
		{
			return "";
		}
		return english ? entry.EnglishArtist : entry.JapaneseArtist;
	}

	internal static List<SongPack> Packs()
	{
		List<PackEntry> source;
		lock (Gate)
		{
			source = _packs;
		}
		List<SongPack> list = new List<SongPack>(source.Count);
		foreach (PackEntry p in source)
		{
			list.Add(new SongPack
			{
				Id = p.Id,
				Slug = p.Slug,
				Names = new Dictionary<string, string>(p.Names, StringComparer.Ordinal),
				SongIds = new List<string>(p.SongIds),
				Artwork = p.Artwork,
				CompletedArtwork = p.CompletedArtwork,
				BackgroundArtwork = p.BackgroundArtwork,
				BackgroundFrame = p.BackgroundFrame,
				CompletedFrame = p.CompletedFrame
			});
		}
		return list;
	}

	internal static List<ChartRating> ConstantsFromGame(DataAccess access)
	{
		List<ChartRating> list = new List<ChartRating>();
		SongData songData = access?.SongData;
		if ((UnityEngine.Object)(object)songData == (UnityEngine.Object)null || songData.allSongInfo == null)
		{
			return list;
		}
		for (int i = 0; i < songData.allSongInfo.Length; i++)
		{
			SongInfo info = songData.allSongInfo[i];
			if (info == null || info.ChartInfos == null)
			{
				continue;
			}
			string id = info.Id.Value.ToString(CultureInfo.InvariantCulture);
			for (int j = 0; j < info.ChartInfos.Length; j++)
			{
				SongChartInfo chart = info.ChartInfos[j];
				if (chart == null || !chart.Available)
				{
					continue;
				}
				string diff = chart.Difficulty switch
				{
					ChartDifficultyFlag.Minimal => "Minimal", 
					ChartDifficultyFlag.Evolved => "Evolved", 
					ChartDifficultyFlag.Ultimate => "Ultimate", 
					ChartDifficultyFlag.Forbidden => "Forbidden", 
					_ => ""
				};
				if (diff.Length > 0)
				{
					list.Add(new ChartRating
					{
						SongId = id,
						Difficulty = diff,
						Constant = chart.Rating
					});
				}
			}
		}
		return list;
	}
}
