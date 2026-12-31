using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FrozenRA;

public static class CompletionRecords
{
	private static readonly object Gate = new object();

	private static string _root;

	private static long _stamp;

	private static long _length;

	private static List<(string Id, string Difficulty, double Constant)> _entries;

	public static CompletionMedal MedalFor(CompletionCounts counts)
	{
		if (counts == null || counts.Total <= 0)
		{
			return null;
		}
		if (counts.PD == counts.Total)
		{
			return new CompletionMedal
			{
				Glyph = "神",
				Status = "PD",
				Color = "#FF8DD7"
			};
		}
		if (counts.FL == counts.Total)
		{
			return new CompletionMedal
			{
				Glyph = "極",
				Status = "FL",
				Color = "#B699FF"
			};
		}
		if (counts.EXPlus == counts.Total)
		{
			return new CompletionMedal
			{
				Glyph = "将",
				Status = "EX+",
				Color = "#D0B8FF"
			};
		}
		return null;
	}

	public static string NormalizeLevel(string value)
	{
		if (value == "all")
		{
			return value;
		}
		if (!double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var result) || !double.IsFinite(result) || result < 1.0 || result > 15.0 || Math.Abs(result * 10.0 - Math.Round(result * 10.0)) > 1E-08 || (result < 10.0 && Math.Abs(result - Math.Round(result)) > 1E-08))
		{
			throw new InvalidDataException("请选择 1～14 的整数等级，或 10.0～15.0 的定数（间隔 0.1）");
		}
		if (result < 10.0 || (result < 15.0 && value.IndexOf('.') < 0))
		{
			return result.ToString("0", CultureInfo.InvariantCulture);
		}
		return result.ToString("0.0", CultureInfo.InvariantCulture);
	}

	public static string FormatConstant(double value)
	{
		return value.ToString((value < 10.0 && value == Math.Round(value)) ? "0" : "0.0", CultureInfo.InvariantCulture);
	}

	public static string NormalizeDifficulty(string value)
	{
		switch (value?.Trim().ToUpperInvariant())
		{
		case "ALL":
		case "":
		case null:
			return "all";
		case "MIN":
		case "MINIMAL":
			return "MIN";
		case "EVO":
		case "EVOLVED":
			return "EVO";
		case "ULT":
		case "ULTIMATE":
			return "ULT";
		case "FBD":
		case "FORBIDDEN":
			return "FBD";
		default:
			throw new InvalidDataException("请选择全部难度、MIN、EVO、ULT 或 FBD");
		}
	}

	private static string DifficultyFlag(string difficulty)
	{
		return difficulty switch
		{
			"MIN" => "Minimal", 
			"EVO" => "Evolved", 
			"ULT" => "Ultimate", 
			"FBD" => "Forbidden", 
			_ => null, 
		};
	}

	private static bool Aggregate(string level)
	{
		if (level != "all" && level.IndexOf('.') < 0 && int.TryParse(level, out var result) && result >= 10)
		{
			return result <= 14;
		}
		return false;
	}

	private static List<(string Id, string Difficulty, double Constant)> Entries()
	{
		lock (Gate)
		{
			string root = AppearanceStore.Root;
			FileInfo fileInfo = new FileInfo(Path.Combine(root, "const.json"));
			if (!fileInfo.Exists)
			{
				throw new FileNotFoundException("尚未找到定数表，请等待游戏成绩读取完成", fileInfo.FullName);
			}
			if (_entries != null && _root == root && _stamp == fileInfo.LastWriteTimeUtc.Ticks && _length == fileInfo.Length)
			{
				return _entries;
			}
			Dictionary<string, double>? dictionary = JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(fileInfo.FullName));
			List<(string, string, double)> list = new List<(string, string, double)>();
			foreach (KeyValuePair<string, double> item in dictionary)
			{
				string[] array = item.Key.Split('|');
				if (array.Length == 2 && double.IsFinite(item.Value) && !(item.Value <= 0.0))
				{
					bool flag;
					switch (array[1])
					{
					case "Minimal":
					case "Evolved":
					case "Ultimate":
					case "Forbidden":
						flag = true;
						break;
					default:
						flag = false;
						break;
					}
					if (flag)
					{
						list.Add((array[0], array[1], item.Value));
					}
				}
			}
			_root = root;
			_stamp = fileInfo.LastWriteTimeUtc.Ticks;
			_length = fileInfo.Length;
			return _entries = list;
		}
	}

	public static string Label(string language, string zh, string ja, string en)
	{
		if (!(language == "en"))
		{
			if (!(language == "ja"))
			{
				return zh;
			}
			return ja;
		}
		return en;
	}

	public static CompletionView Create(string selected, List<ChartRating> scores, AppearanceTheme theme, string name, double rating, string selectedPack = "", string selectedDifficulty = "all")
	{
		string language = theme.InterfaceLanguage;
		string level = NormalizeLevel(selected);
		string text = NormalizeDifficulty(selectedDifficulty);
		string flag = DifficultyFlag(text);
		List<(string, string, double)> source = Entries();
		SongPack songPack = SongPacks.Find(selectedPack);
		List<(string Id, string Difficulty, double Constant)> difficultyEntries = source.Where(((string Id, string Difficulty, double Constant) e) => flag == null || e.Difficulty == flag).ToList();
		HashSet<string> membership = ((songPack == null) ? null : new HashSet<string>(songPack.SongIds));
		List<(string, string, double)> list = difficultyEntries.Where(((string Id, string Difficulty, double Constant) e) => membership == null || membership.Contains(e.Id)).ToList();
		List<CompletionLevel> list2 = list.Where(((string Id, string Difficulty, double Constant) e) => e.Constant <= 15.0 && (e.Constant >= 10.0 || e.Constant == Math.Round(e.Constant))).GroupBy(((string Id, string Difficulty, double Constant) e) => FormatConstant(e.Constant)).Select((IGrouping<string, (string Id, string Difficulty, double Constant)> g) => new CompletionLevel
		{
			Level = g.Key,
			Label = g.Key,
			Total = g.Count()
		})
			.ToList();
		int band;
		for (band = 10; band <= 14; band++)
		{
			int num = Enumerable.Count(list, ((string Id, string Difficulty, double Constant) e) => e.Constant >= (double)band && e.Constant < (double)(band + 1));
			if (num > 0)
			{
				string text2 = band.ToString(CultureInfo.InvariantCulture);
				list2.Add(new CompletionLevel
				{
					Level = text2,
					Label = text2 + Label(language, "（全部）", "（すべて）", " (all)"),
					IsAggregate = true,
					Total = num
				});
			}
		}
		list2 = (from l in list2
			orderby double.Parse(l.Level, CultureInfo.InvariantCulture), (!l.IsAggregate) ? 1 : 0
			select l).ToList();
		list2.Insert(0, new CompletionLevel
		{
			Level = "all",
			Label = Label(language, "全部等级", "全レベル", "All levels"),
			Total = list.Count
		});
		if (!list2.Any((CompletionLevel l) => l.Level == level))
		{
			level = "all";
		}
		double number = ((level == "all") ? 0.0 : double.Parse(level, CultureInfo.InvariantCulture));
		bool aggregate = Aggregate(level);
		Dictionary<string, ChartRating> dictionary = new Dictionary<string, ChartRating>();
		if (scores != null)
		{
			foreach (ChartRating score in scores)
			{
				string key = score.SongId + "|" + score.Difficulty;
				if (!dictionary.TryGetValue(key, out var value) || score.Score > value.Score)
				{
					dictionary[key] = score;
				}
			}
		}
		List<CompletionChart> list3 = new List<CompletionChart>();
		foreach (var item in list.Where(((string Id, string Difficulty, double Constant) e) =>
		{
			if (!(level == "all"))
			{
				if (!aggregate)
				{
					return Math.Abs(e.Constant - number) < 1E-08;
				}
				if (e.Constant >= number)
				{
					return e.Constant < number + 1.0;
				}
				return false;
			}
			return true;
		}))
		{
			dictionary.TryGetValue(item.Item1 + "|" + item.Item2, out var value2);
			ChartRating chartRating = new ChartRating
			{
				SongId = item.Item1,
				Difficulty = item.Item2,
				Constant = item.Item3,
				Score = (value2?.Score ?? 0),
				PaceValue = (value2?.PaceValue ?? 0),
				Rating = (value2?.Rating ?? 0.0),
				IsClear = (value2?.IsClear ?? false),
				IsFC = (value2?.IsFC ?? false),
				IsPM = (value2?.IsPM ?? false)
			};
			bool flag2 = value2 != null && (chartRating.IsClear || chartRating.IsFC || chartRating.IsPM);
			string baseName = SongInfoCache.GetBaseName(item.Item1);
			list3.Add(new CompletionChart
			{
				SongId = item.Item1,
				Difficulty = item.Item2,
				Constant = item.Item3,
				BaseName = baseName,
				Title = SongLocalization.Title(item.Item1, baseName, SongInfoCache.GetName(item.Item1), theme.State.TitleLanguage),
				Artist = SongLocalization.Artist(item.Item1, baseName, SongInfoCache.GetArtist(item.Item1), theme.State.TitleLanguage),
				Played = (value2 != null),
				Score = value2?.Score,
				Dive = value2?.PaceValue,
				Rating = value2?.Rating,
				IsClear = flag2,
				IsFC = (chartRating.IsFC || chartRating.IsPM),
				IsPM = chartRating.IsPM,
				Grade = ((value2 == null) ? "—" : ChartBadge.Grade(chartRating.Score)),
				Status = ((value2 == null) ? Label(language, "未游玩", "未プレイ", "Unplayed") : (chartRating.IsPM ? "PD" : (chartRating.IsFC ? "FL" : (flag2 ? "CLEAR" : Label(language, "未通关", "未クリア", "Not cleared"))))),
				Chart = chartRating
			});
		}
		list3 = list3.OrderByDescending((CompletionChart c) => (!((level == "all") | aggregate)) ? 0.0 : c.Constant).ThenBy((CompletionChart c) => c.Title, StringComparer.OrdinalIgnoreCase).ThenBy((CompletionChart c) => c.Difficulty)
			.ToList();
		CompletionCounts counts = new CompletionCounts
		{
			Total = list3.Count,
			Played = Enumerable.Count(list3, (CompletionChart c) => c.Played),
			Clear = Enumerable.Count(list3, (CompletionChart c) => c.IsClear),
			EX = Enumerable.Count(list3, (CompletionChart c) => c.Score >= 98000000),
			EXPlus = Enumerable.Count(list3, (CompletionChart c) => c.Score >= 99000000),
			FL = Enumerable.Count(list3, (CompletionChart c) => c.IsFC),
			PD = Enumerable.Count(list3, (CompletionChart c) => c.IsPM)
		};
		string text3 = songPack?.Name(language) ?? Label(language, "全部曲包", "全パック", "All packs");
		string text4 = ((level == "all") ? Label(language, "全部等级", "全レベル", "All levels") : (((aggregate || number < 10.0) ? Label(language, "等级 ", "レベル ", "Level ") : Label(language, "定数 ", "定数 ", "Constant ")) + level + (aggregate ? Label(language, "（全部）", "（すべて）", " (all)") : "")));
		List<CompletionPack> list4 = (from p in SongPacks.All()
			select new CompletionPack
			{
				Id = p.Id,
				Name = p.Name(language),
				Artwork = p.Artwork,
				Total = Enumerable.Count(difficultyEntries, ((string Id, string Difficulty, double Constant) e) => p.SongIds.Contains(e.Id))
			}).ToList();
		list4.Insert(0, new CompletionPack
		{
			Id = "",
			Name = Label(language, "全部曲包", "全パック", "All packs"),
			Total = difficultyEntries.Count
		});
		CompletionView completionView = new CompletionView();
		completionView.Level = level;
		completionView.PackId = songPack?.Id ?? "";
		completionView.Difficulty = text;
		completionView.PackName = text3;
		completionView.PackArtwork = songPack?.Artwork;
		completionView.Language = language;
		completionView.Title = text3 + " · " + ((text == "all") ? "" : (text + " · ")) + text4 + " · " + Label(language, "完成表", "達成表", "Completion table");
		completionView.PlayerName = name;
		completionView.RatingDisplay = RatingDeltaEffect.FormatRating(rating);
		completionView.Counts = counts;
		completionView.Medal = MedalFor(counts);
		completionView.Levels = list2;
		completionView.Packs = list4;
		completionView.Charts = list3;
		return completionView;
	}

	public static string NewExportPath(string level, string directory)
	{
		return NewPath(NormalizeLevel(level) + "完成表", directory);
	}

	public static string NewExportPath(CompletionView view, string directory)
	{
		List<string> list = new List<string>();
		string text = NormalizeDifficulty(view.Difficulty);
		if (view.PackId.Length > 0 || (view.Level == "all" && text == "all"))
		{
			list.Add(view.PackName);
		}
		if (text != "all")
		{
			list.Add(text);
		}
		if (view.Level != "all")
		{
			list.Add(view.Level);
		}
		string text2 = string.Join("_", list) + ((view.Language == "en" && list.Count > 0) ? "_" : "") + Label(view.Language, "完成表", "達成表", "Completion table");
		char[] invalidFileNameChars = Path.GetInvalidFileNameChars();
		foreach (char oldChar in invalidFileNameChars)
		{
			text2 = text2.Replace(oldChar, '_');
		}
		return NewPath(text2, directory);
	}

	private static string NewPath(string stem, string directory)
	{
		int num = 1;
		string text;
		while (true)
		{
			text = Path.Combine(directory, stem + ((num == 1) ? "" : ("_" + num.ToString(CultureInfo.InvariantCulture))) + ".png");
			if (!File.Exists(text))
			{
				break;
			}
			num++;
		}
		return text;
	}
}
