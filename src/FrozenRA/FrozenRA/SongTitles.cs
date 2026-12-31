using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FrozenRA.Core;

namespace FrozenRA;

internal static class SongTitles
{
	private static Dictionary<string, int> _lamps = new Dictionary<string, int>(StringComparer.Ordinal);

	private static readonly object Gate = new object();

	private static AppearanceTheme _cachedTheme;

	private static Dictionary<string, int> _cachedLamps;

	private static StoryProgress.Snapshot _cachedStory;

	private static SongTitleBadge _cachedBadge = SongTitleBadge.None;

	private static long _cachedArchiveRevision = -1L;

	private static string _cachedId;

	private static string _cachedTier;

	private static string _cachedLanguage;

	internal static int Bit(string difficulty)
	{
		return difficulty switch
		{
			"Minimal" => 1, 
			"Evolved" => 2, 
			"Ultimate" => 4, 
			"Forbidden" => 8, 
			_ => 0, 
		};
	}

	internal static bool Unlocked(int mask, string tier)
	{
		if (!(tier == "gold"))
		{
			if (tier == "rainbow")
			{
				return (mask & 0xF) == 15;
			}
			return false;
		}
		return (mask & 7) == 7;
	}

	internal static void Publish(IEnumerable<ChartBest> scores)
	{
		Dictionary<string, int> dictionary = new Dictionary<string, int>(StringComparer.Ordinal);
		foreach (ChartBest score in scores)
		{
			if (score.PerfectDive)
			{
				dictionary.TryGetValue(score.Chart.SongId, out var value);
				dictionary[score.Chart.SongId] = value | Bit(score.Chart.Difficulty);
			}
		}
		Volatile.Write(ref _lamps, dictionary);
	}

	internal static IEnumerable<(string Id, string Tier)> Earned()
	{
		foreach (KeyValuePair<string, int> pair in Volatile.Read(ref _lamps))
		{
			if (StoryProgress.Known(pair.Key))
			{
				if (Unlocked(pair.Value, "gold"))
				{
					yield return (Id: pair.Key, Tier: "gold");
				}
				if (Unlocked(pair.Value, "rainbow"))
				{
					yield return (Id: pair.Key, Tier: "rainbow");
				}
			}
		}
	}

	internal static string Title(string id, AppearanceTheme theme)
	{
		return SongLocalization.Title(id, SongInfoCache.GetBaseName(id), SongInfoCache.GetName(id), theme.State.TitleLanguage);
	}

	internal static bool CanEquip(string id, string tier)
	{
		if (!string.IsNullOrEmpty(id) && StoryProgress.Known(id))
		{
			if (!CollectibleArchive.HasTitle(id, tier))
			{
				if (Volatile.Read(ref _lamps).TryGetValue(id, out var value))
				{
					return Unlocked(value, tier);
				}
				return false;
			}
			return true;
		}
		return false;
	}

	internal static SongTitleBadge Equipped(AppearanceTheme theme)
	{
		if (string.IsNullOrEmpty(theme.SongTitleId))
		{
			return SongTitleBadge.None;
		}
		Dictionary<string, int> dictionary = Volatile.Read(ref _lamps);
		StoryProgress.Snapshot current = StoryProgress.Current;
		long revision = CollectibleArchive.Revision;
		lock (Gate)
		{
			if (revision == _cachedArchiveRevision && current == _cachedStory && theme == _cachedTheme && dictionary == _cachedLamps && theme.SongTitleId == _cachedId && theme.SongTitleTier == _cachedTier && theme.State.TitleLanguage == _cachedLanguage)
			{
				return _cachedBadge;
			}
			_cachedTheme = theme;
			_cachedLamps = dictionary;
			_cachedStory = current;
			_cachedArchiveRevision = revision;
			_cachedId = theme.SongTitleId;
			_cachedTier = theme.SongTitleTier;
			_cachedLanguage = theme.State.TitleLanguage;
			int value;
			return _cachedBadge = ((current != null && current.Known(theme.SongTitleId) && (CollectibleArchive.HasTitle(theme.SongTitleId, theme.SongTitleTier) || (dictionary.TryGetValue(theme.SongTitleId, out value) && Unlocked(value, theme.SongTitleTier)))) ? new SongTitleBadge(theme.SongTitleId, Title(theme.SongTitleId, theme), theme.SongTitleTier) : SongTitleBadge.None);
		}
	}

	internal static List<SongTitleItem> Collection(AppearanceTheme theme)
	{
		Dictionary<string, int> dictionary = Volatile.Read(ref _lamps);
		Dictionary<string, int> dictionary2 = new Dictionary<string, int>(StringComparer.Ordinal);
		foreach (string key2 in RatingRepository.Constants.Keys)
		{
			int num = key2.LastIndexOf('|');
			if (num >= 1)
			{
				string key = key2.Substring(0, num);
				dictionary2.TryGetValue(key, out var value);
				int num2 = value;
				string text = key2;
				int num3 = num + 1;
				dictionary2[key] = num2 | Bit(text.Substring(num3, text.Length - num3));
			}
		}
		foreach (KeyValuePair<string, int> item in dictionary)
		{
			dictionary2.TryGetValue(item.Key, out var value2);
			dictionary2[item.Key] = value2 | item.Value;
		}
		foreach (var title in CollectibleArchive.Titles)
		{
			dictionary2.TryGetValue(title.Id, out var value3);
			dictionary2[title.Id] = value3 | ((title.Tier == "rainbow") ? 15 : 7);
		}
		List<SongTitleItem> list = new List<SongTitleItem>();
		foreach (KeyValuePair<string, int> item2 in dictionary2)
		{
			if (item2.Value != 0 && StoryProgress.Known(item2.Key))
			{
				dictionary.TryGetValue(item2.Key, out var value4);
				string text2 = Title(item2.Key, theme);
				list.Add(new SongTitleItem(item2.Key, text2, "gold", Unlocked(value4, "gold") || CollectibleArchive.HasTitle(item2.Key, "gold"), value4, item2.Value));
				if ((item2.Value & 8) != 0)
				{
					list.Add(new SongTitleItem(item2.Key, text2, "rainbow", Unlocked(value4, "rainbow") || CollectibleArchive.HasTitle(item2.Key, "rainbow"), value4, item2.Value));
				}
			}
		}
		return list.OrderBy((SongTitleItem x) => x.Text, StringComparer.OrdinalIgnoreCase).ThenBy((SongTitleItem x) => x.SongId, StringComparer.Ordinal).ThenBy((SongTitleItem x) => x.Tier)
			.ToList();
	}
}
