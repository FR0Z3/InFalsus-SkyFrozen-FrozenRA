using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using FrozenRA.Core;

namespace FrozenRA;

internal static class RatingRepository
{
	private sealed record PendingSave(string Json, string Root);

	internal static readonly object Gate = new object();

	private static Dictionary<string, double> _constants = new Dictionary<string, double>(StringComparer.Ordinal);

	private static readonly object DiskGate = new object();

	private static PendingSave _pending;

	private static PendingSave _lastRequested;

	private static ScoreLedger _history = new ScoreLedger();

	private static bool _writable = true;

	private static long _nextRetry;

	private static bool _writerActive;

	private static long _constantsStamp;

	internal static IReadOnlyDictionary<string, double> Constants => _constants;

	internal static int ConstantRevision { get; private set; }

	internal static string LastSaveError { get; private set; }

	internal static long WrittenSnapshots { get; private set; }

	internal static void Initialize()
	{
		if (!Flush(5000))
		{
			lock (DiskGate)
			{
				if (_writerActive)
				{
					throw new IOException("Score writer is still active");
				}
			}
		}
		_history = new ScoreLedger();
		_writable = true;
		LastSaveError = null;
		_pending = null;
		_lastRequested = null;
		_nextRetry = 0L;
		StoryProgress.Reset();
		PlayHistoryStore.Initialize();
		CollectibleArchive.Initialize();
		ReloadConstants();
		string text = Path.Combine(AppearanceStore.Root, "scores-data.json");
		if (File.Exists(text) || File.Exists(text + ".bak"))
		{
			try
			{
				_history = ReadCache(ReadSnapshotText(text));
			}
			catch (Exception ex)
			{
				try
				{
					_history = ReadCache(ReadSnapshotText(text + ".bak"));
					Plugin.Logger.LogWarning((object)"[Scores] 已从备份恢复历史成绩");
				}
				catch
				{
					_writable = false;
					LastSaveError = ex.Message;
					Plugin.Logger.LogWarning((object)("[Scores] 保留无法读取的成绩档案，暂不覆盖：" + ex.Message));
				}
			}
		}
		foreach (DetailedPlay item in PlayHistoryStore.ArchivedBests())
		{
			_history.Observe(new PlayRecord(item.Chart, item.Score, item.Dive, item.Clear, item.FullLink, item.PerfectDive));
		}
		Publish(_history, announce: false, persist: false);
		if (_history.Count > 0 || File.Exists(text) || File.Exists(text + ".bak"))
		{
			SaveHistory();
		}
		Plugin.Logger.LogInfo((object)"[Scores] 已恢复模组历史最佳，游戏新成绩将累计合并");
	}

	internal static void PublishGame(ScoreLedger observed, bool announce)
	{
		ChartBest[] array = observed.Snapshot();
		foreach (ChartBest chartBest in array)
		{
			_history.Observe(new PlayRecord(chartBest.Chart, chartBest.Score, chartBest.Dive, chartBest.Clear, chartBest.FullLink, chartBest.PerfectDive));
		}
		Publish(_history, announce, persist: false);
		SaveHistory();
		CollectibleArchive.Reconcile();
	}

	private static void SaveHistory()
	{
		QueueSave(Serialize((from c in _history.Snapshot().Select((ChartBest best) =>
			{
				_constants.TryGetValue(best.Chart.StorageKey, out var value);
				bool flag = double.IsFinite(value) && value > 0.0;
				return new ChartRating
				{
					SongId = best.Chart.SongId,
					Difficulty = best.Chart.Difficulty,
					Score = best.Score,
					PaceValue = best.Dive,
					Constant = (flag ? value : 0.0),
					Rating = (flag ? RatingPolicy.Evaluate(value, best.Score, best.Dive) : 0.0),
					IsClear = best.Clear,
					IsFC = best.FullLink,
					IsPM = best.PerfectDive
				};
			})
			orderby c.Rating descending
			select c).ThenBy((ChartRating c) => c.SongId + "|" + c.Difficulty, StringComparer.Ordinal).ToList(), AppearanceStore.Current.State.Name, Plugin.PlayerRating));
	}

	internal static ScoreLedger ReadCache(string json)
	{
		using (JsonDocument jsonDocument = JsonDocument.Parse(json))
		{
			ScoreLedger scoreLedger = new ScoreLedger();
			if (jsonDocument.RootElement.GetProperty("version").GetInt32() != 1)
			{
				throw new InvalidDataException("不支持的成绩快照版本");
			}
			foreach (JsonElement item in jsonDocument.RootElement.GetProperty("charts").EnumerateArray())
			{
				scoreLedger.Observe(new PlayRecord(new ChartId(item.GetProperty("songId").ToString(), item.GetProperty("difficulty").GetString()), item.GetProperty("score").GetUInt64(), item.GetProperty("dive").GetInt32(), Flag(item, "isClear"), Flag(item, "isFC"), Flag(item, "isPM")));
			}
			return scoreLedger;
		}
		static bool Flag(JsonElement value, string name)
		{
			if (value.TryGetProperty(name, out var value2))
			{
				return value2.ValueKind == JsonValueKind.True;
			}
			return false;
		}
	}

	internal static string ReadSnapshotText(string file)
	{
		using FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		using StreamReader streamReader = new StreamReader(stream);
		return streamReader.ReadToEnd();
	}

	internal static bool ReloadConstants()
	{
		FileInfo fileInfo = new FileInfo(Path.Combine(AppearanceStore.Root, "const.json"));
		if (!fileInfo.Exists || fileInfo.LastWriteTimeUtc.Ticks == _constantsStamp)
		{
			return false;
		}
		Dictionary<string, double>? dictionary = JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(fileInfo.FullName));
		Dictionary<string, double> dictionary2 = new Dictionary<string, double>(StringComparer.Ordinal);
		foreach (KeyValuePair<string, double> item in dictionary)
		{
			if (double.IsFinite(item.Value) && item.Value > 0.0 && item.Key.Contains('|'))
			{
				dictionary2[item.Key] = item.Value;
			}
		}
		_constants = dictionary2;
		_constantsStamp = fileInfo.LastWriteTimeUtc.Ticks;
		ConstantRevision++;
		return true;
	}

	internal static void AddMissingConstants(IEnumerable<(ChartId Chart, int Level)> charts)
	{
		Dictionary<string, double> dictionary = new Dictionary<string, double>(_constants, StringComparer.Ordinal);
		foreach (var chart in charts)
		{
			if (chart.Chart.IsValid && chart.Level > 0)
			{
				dictionary.TryAdd(chart.Chart.StorageKey, chart.Level);
			}
		}
		if (dictionary.Count != _constants.Count)
		{
			AtomicWrite(Path.Combine(AppearanceStore.Root, "const.json"), JsonSerializer.Serialize(dictionary, AppearanceStore.JsonOptions));
			_constants = dictionary;
			_constantsStamp = File.GetLastWriteTimeUtc(Path.Combine(AppearanceStore.Root, "const.json")).Ticks;
			ConstantRevision++;
		}
	}

	internal static void Publish(ScoreLedger ledger, bool announce, bool persist = true)
	{
		RatedChart[] source = ledger.Rate(_constants);
		List<ChartRating> list = source.Select((RatedChart chart) => new ChartRating
		{
			SongId = chart.Best.Chart.SongId,
			Difficulty = chart.Best.Chart.Difficulty,
			Score = chart.Best.Score,
			PaceValue = chart.Best.Dive,
			Constant = chart.Constant,
			Rating = chart.Rating,
			IsClear = chart.Best.Clear,
			IsFC = chart.Best.FullLink,
			IsPM = chart.Best.PerfectDive
		}).ToList();
		RatingSummary ratingSummary = RatingPolicy.Summarize(source.Select((RatedChart chart) => chart.Rating));
		string name = AppearanceStore.Current.State.Name;
		lock (Gate)
		{
			ChartBest[] array = ledger.Snapshot();
			SongTitles.Publish(array);
			PackBackgrounds.Publish(array);
			if (announce && Plugin.FirstRatingReady)
			{
				Plugin.SetRatingDelta(Plugin.PlayerRating, ratingSummary.Potential);
			}
			Plugin.PlayerName = name;
			Plugin.PlayerRating = ratingSummary.Potential;
			Plugin.ChartRatings = list;
			Plugin.FirstRatingReady = true;
		}
		if (persist)
		{
			QueueSave(Serialize(list, name, ratingSummary.Potential));
		}
	}

	internal static string Serialize(List<ChartRating> charts, string name, double rating)
	{
		return JsonSerializer.Serialize(new
		{
			version = 1,
			updatedAt = DateTimeOffset.Now,
			playerName = name,
			playerRating = rating,
			charts = charts.Select((ChartRating chart) => new
			{
				songId = chart.SongId,
				difficulty = chart.Difficulty,
				score = chart.Score,
				constant = chart.Constant,
				dive = chart.PaceValue,
				rating = chart.Rating,
				isClear = chart.IsClear,
				isFC = chart.IsFC,
				isPM = chart.IsPM,
				grade = ChartBadge.Grade(chart.Score),
				clear = ChartBadge.Clear(chart)
			})
		}, AppearanceStore.JsonOptions);
	}

	internal static void QueueSave(string json)
	{
		lock (DiskGate)
		{
			if (!_writable)
			{
				return;
			}
			_pending = (_lastRequested = new PendingSave(json, AppearanceStore.Root));
			if (!_writerActive)
			{
				_writerActive = true;
				ThreadPool.QueueUserWorkItem((object? _) =>
				{
					WritePending();
				});
			}
		}
	}

	private static void WritePending()
	{
		while (true)
		{
			PresentationState.WaitForIdle();
			PendingSave pending;
			lock (DiskGate)
			{
				pending = _pending;
				_pending = null;
				if (pending == null)
				{
					_writerActive = false;
					Monitor.PulseAll(DiskGate);
					break;
				}
			}
			string json = pending.Json;
			try
			{
				string text = Path.Combine(pending.Root, "scores-data.json");
				AtomicWrite(text, json);
				PresentationState.WaitForIdle();
				AtomicWrite(text + ".bak", json);
				using JsonDocument jsonDocument = JsonDocument.Parse(json);
				string[] array = (from chart in jsonDocument.RootElement.GetProperty("charts").EnumerateArray()
					select chart.GetProperty("songId").GetString() + " | " + chart.GetProperty("difficulty").GetString() + " | " + chart.GetProperty("score").GetUInt64().ToString(CultureInfo.InvariantCulture) + " | " + chart.GetProperty("rating").GetDouble().ToString("F6", CultureInfo.InvariantCulture)).ToArray();
				AtomicWrite(Path.Combine(pending.Root, "scores.txt"), string.Join(Environment.NewLine, array));
				AtomicWrite(Path.Combine(pending.Root, "b30.txt"), string.Join(Environment.NewLine, array.Take(30)));
				LastSaveError = null;
				WrittenSnapshots++;
			}
			catch (Exception ex)
			{
				LastSaveError = ex.Message;
				Plugin.Logger.LogWarning((object)("[Scores] 成绩快照保存失败：" + ex.Message));
			}
		}
	}

	internal static void RetrySave()
	{
		if (!_writable || LastSaveError == null || Environment.TickCount64 < _nextRetry)
		{
			return;
		}
		_nextRetry = Environment.TickCount64 + 5000;
		lock (DiskGate)
		{
			if (!_writerActive && !(_lastRequested == null))
			{
				_pending = _lastRequested;
				_writerActive = true;
				ThreadPool.QueueUserWorkItem((object? _) =>
				{
					WritePending();
				});
			}
		}
	}

	internal static bool Flush(int milliseconds)
	{
		long num = Environment.TickCount64 + milliseconds;
		lock (DiskGate)
		{
			while (_writerActive)
			{
				int num2 = (int)Math.Max(0L, num - Environment.TickCount64);
				if (num2 == 0)
				{
					return false;
				}
				Monitor.Wait(DiskGate, num2);
			}
			return LastSaveError == null;
		}
	}

	internal static void AtomicWrite(string destination, string content)
	{
		string text = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			File.WriteAllText(text, content);
			int num = 0;
			while (true)
			{
				try
				{
					File.Move(text, destination, overwrite: true);
					break;
				}
				catch (IOException) when (num < 8)
				{
					Thread.Sleep(Math.Min(200, 5 << num));
				}
				catch (UnauthorizedAccessException) when (num < 8 && File.Exists(destination))
				{
					Thread.Sleep(Math.Min(200, 5 << num));
				}
				num++;
			}
		}
		finally
		{
			if (File.Exists(text))
			{
				File.Delete(text);
			}
		}
	}
}
