using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FrozenRA.Core;

namespace FrozenRA;

internal static class PackBackgrounds
{
	private sealed record Progress(SongPack Pack, ulong Score, int PerfectDive, int Total);

	private static Dictionary<string, ChartBest> _scores = new Dictionary<string, ChartBest>(StringComparer.Ordinal);

	private static readonly object Gate = new object();

	private static Dictionary<string, ChartBest> _source;

	private static IReadOnlyDictionary<string, double> _constants;

	private static string _root;

	private static List<Progress> _progress = new List<Progress>();

	private static AppearanceTheme _theme;

	private static List<Progress> _badgeProgress;

	private static StoryProgress.Snapshot _story;

	private static long _archiveRevision = -1L;

	private static string _id;

	private static string _tier;

	private static string _language;

	private static string _variant;

	private static PackBackgroundBadge _badge = PackBackgroundBadge.None;

	internal static double Threshold(string tier)
	{
		return tier switch
		{
			"static" => 99.0, 
			"flow" => 99.5, 
			"prism" => 100.0, 
			_ => 0.0, 
		};
	}

	internal static bool Unlocked(ulong score, int pd, int total, string tier)
	{
		bool flag = total > 0;
		if (flag)
		{
			flag = tier switch
			{
				"static" => score >= (ulong)((long)total * 99000000L), 
				"flow" => score >= (ulong)((long)total * 99500000L), 
				"prism" => pd == total, 
				_ => false, 
			};
		}
		return flag;
	}

	internal static void Publish(IEnumerable<ChartBest> charts)
	{
		Dictionary<string, ChartBest> dictionary = new Dictionary<string, ChartBest>(StringComparer.Ordinal);
		foreach (ChartBest chart in charts)
		{
			dictionary[chart.Chart.SongId + "|" + chart.Chart.Difficulty] = chart;
		}
		Volatile.Write(ref _scores, dictionary);
	}

	private static List<Progress> Progresses()
	{
		Dictionary<string, ChartBest> dictionary = Volatile.Read(ref _scores);
		IReadOnlyDictionary<string, double> constants = RatingRepository.Constants;
		string root = AppearanceStore.Root;
		lock (Gate)
		{
			if (dictionary == _source && constants == _constants && root == _root)
			{
				return _progress;
			}
			List<Progress> list = new List<Progress>();
			foreach (SongPack item in SongPacks.All())
			{
				HashSet<string> hashSet = new HashSet<string>(item.SongIds, StringComparer.Ordinal);
				int num = 0;
				int num2 = 0;
				ulong num3 = 0uL;
				foreach (KeyValuePair<string, double> item2 in constants)
				{
					if (!double.IsFinite(item2.Value) || item2.Value <= 0.0)
					{
						continue;
					}
					int num4 = item2.Key.LastIndexOf('|');
					if (num4 < 1 || !hashSet.Contains(item2.Key.Substring(0, num4)))
					{
						continue;
					}
					string key = item2.Key;
					int num5 = num4 + 1;
					bool flag;
					switch (key.Substring(num5, key.Length - num5))
					{
					case "Minimal":
					case "Evolved":
					case "Ultimate":
						flag = true;
						break;
					default:
						flag = false;
						break;
					}
					if (!flag)
					{
						continue;
					}
					num++;
					if (dictionary.TryGetValue(item2.Key, out var value))
					{
						num3 += Math.Min(value.Score, 100000000uL);
						if (value.PerfectDive)
						{
							num2++;
						}
					}
				}
				list.Add(new Progress(item, num3, num2, num));
			}
			_source = dictionary;
			_constants = constants;
			_root = root;
			return _progress = list;
		}
	}

	private static bool Visible(SongPack pack, StoryProgress.Snapshot story)
	{
		if (story != null)
		{
			return pack.SongIds.Any(story.Known);
		}
		return false;
	}

	private static bool VariantAllowed(SongPack pack, string variant, StoryProgress.Snapshot story)
	{
		if (!(variant == "base"))
		{
			if (variant == "complete" && !string.IsNullOrEmpty(pack.CompletedArtwork))
			{
				return story?.Completed(pack.Id) ?? false;
			}
			return false;
		}
		return true;
	}

	private static string Artwork(SongPack pack, string variant)
	{
		string text;
		if (!(variant == "complete"))
		{
			text = pack.BackgroundArtwork;
			if (text == null)
			{
				return pack.Artwork;
			}
		}
		else
		{
			text = pack.CompletedArtwork;
		}
		return text;
	}

	internal static PackBackgroundBadge Badge(SongPack pack, string tier, string variant, string language)
	{
		return new PackBackgroundBadge(pack.Id, pack.Name(language), tier, Artwork(pack, variant), variant, (variant == "complete") ? pack.CompletedFrame : pack.BackgroundFrame);
	}

	internal static IEnumerable<(string Id, string Tier)> Earned()
	{
		StoryProgress.Snapshot story = StoryProgress.Current;
		foreach (Progress p in Progresses())
		{
			if (Visible(p.Pack, story))
			{
				if (Unlocked(p.Score, p.PerfectDive, p.Total, "static"))
				{
					yield return (Id: p.Pack.Id, Tier: "static");
				}
				if (Unlocked(p.Score, p.PerfectDive, p.Total, "flow"))
				{
					yield return (Id: p.Pack.Id, Tier: "flow");
				}
				if (Unlocked(p.Score, p.PerfectDive, p.Total, "prism"))
				{
					yield return (Id: p.Pack.Id, Tier: "prism");
				}
			}
		}
	}

	internal static List<PackBackgroundItem> Collection(AppearanceTheme theme)
	{
		StoryProgress.Snapshot current = StoryProgress.Current;
		List<PackBackgroundItem> list = new List<PackBackgroundItem>();
		foreach (Progress item in Progresses())
		{
			if (!Visible(item.Pack, current))
			{
				continue;
			}
			string[] array = new string[2] { "base", "complete" };
			foreach (string variant in array)
			{
				if (VariantAllowed(item.Pack, variant, current))
				{
					string[] array2 = new string[3] { "static", "flow", "prism" };
					foreach (string tier in array2)
					{
						list.Add(new PackBackgroundItem(item.Pack.Id, item.Pack.Name(theme.InterfaceLanguage), tier, Artwork(item.Pack, variant), item.Total, item.Score, (ulong)item.Total * 100000000uL, item.PerfectDive, Threshold(tier), Unlocked(item.Score, item.PerfectDive, item.Total, tier) || CollectibleArchive.HasBackground(item.Pack.Id, tier), variant));
					}
				}
			}
		}
		return list;
	}

	internal static bool CanEquip(string id, string tier, string variant = "base")
	{
		StoryProgress.Snapshot story = StoryProgress.Current;
		return Progresses().Any((Progress p) => p.Pack.Id == id && Visible(p.Pack, story) && VariantAllowed(p.Pack, variant, story) && (Unlocked(p.Score, p.PerfectDive, p.Total, tier) || CollectibleArchive.HasBackground(p.Pack.Id, tier)));
	}

	internal static PackBackgroundBadge Equipped(AppearanceTheme theme)
	{
		if (string.IsNullOrEmpty(theme.PackBackgroundId))
		{
			return PackBackgroundBadge.None;
		}
		List<Progress> list = Progresses();
		StoryProgress.Snapshot current = StoryProgress.Current;
		long revision = CollectibleArchive.Revision;
		lock (Gate)
		{
			if (revision == _archiveRevision && current == _story && theme == _theme && list == _badgeProgress && _id == theme.PackBackgroundId && _tier == theme.PackBackgroundTier && _variant == theme.PackBackgroundVariant && _language == theme.InterfaceLanguage)
			{
				return _badge;
			}
			_theme = theme;
			_badgeProgress = list;
			_story = current;
			_archiveRevision = revision;
			_id = theme.PackBackgroundId;
			_tier = theme.PackBackgroundTier;
			_variant = theme.PackBackgroundVariant;
			_language = theme.InterfaceLanguage;
			Progress progress = list.FirstOrDefault((Progress x) => x.Pack.Id == _id);
			return _badge = ((progress != null && Visible(progress.Pack, current) && VariantAllowed(progress.Pack, _variant, current) && (Unlocked(progress.Score, progress.PerfectDive, progress.Total, _tier) || CollectibleArchive.HasBackground(progress.Pack.Id, _tier))) ? Badge(progress.Pack, _tier, _variant, _language) : PackBackgroundBadge.None);
		}
	}
}
