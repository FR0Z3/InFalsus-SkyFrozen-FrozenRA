using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using FrozenRA.Core;

namespace FrozenRA;

internal static class PlayHistoryStore
{
	private sealed record PendingSave(Dictionary<ChartId, PlayHistoryChart> Recent, Dictionary<ChartId, DetailedPlay> Best, string Root);

	private static Dictionary<ChartId, PlayHistoryChart> _current = new Dictionary<ChartId, PlayHistoryChart>();

	private static readonly object DiskGate = new object();

	private static readonly JsonSerializerOptions DiskJson = new JsonSerializerOptions(AppearanceStore.JsonOptions)
	{
		WriteIndented = false,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
	};

	private static Dictionary<ChartId, DetailedPlay> _best = new Dictionary<ChartId, DetailedPlay>();

	private static PendingSave _pending;

	private static bool _bestWritable = true;

	private static string _root;

	private static long _nextRetry;

	private static string _archiveError;

	private static string _recentError;

	private static bool _writing;

	private static bool _writable = true;

	private static long _revision;

	private static PlayHistoryLedger _published;

	private static long _publishedRevision = -1L;

	internal static long Revision => Interlocked.Read(ref _revision);

	internal static string LastSaveError => _archiveError ?? _recentError;

	private static string FilePath => Path.Combine(AppearanceStore.Root, "play-history.json");

	internal static IEnumerable<DetailedPlay> Enumerate(PlayHistoryChart chart)
	{
		PlayHistoryNode node = chart?.Head;
		while (node != null)
		{
			yield return node.Play;
			node = node.Next;
		}
	}

	private static IEnumerable<DetailedPlay> DiskRows(Dictionary<ChartId, PlayHistoryChart> snapshot)
	{
		int count = 0;
		foreach (PlayHistoryChart value in snapshot.Values)
		{
			foreach (DetailedPlay item in Enumerate(value))
			{
				if ((count++ & 0xFF) == 0)
				{
					PresentationState.WaitForIdle();
				}
				yield return item;
			}
		}
	}

	internal static void Initialize()
	{
		Flush(5000);
		lock (DiskGate)
		{
			if (_writing)
			{
				throw new IOException("History writer is still active");
			}
		}
		_root = AppearanceStore.Root;
		_writable = true;
		_bestWritable = true;
		_archiveError = null;
		_recentError = null;
		_published = null;
		_publishedRevision = -1L;
		Dictionary<ChartId, DetailedPlay> value = new Dictionary<ChartId, DetailedPlay>();
		string text = Path.Combine(_root, "play-best.json");
		if (File.Exists(text) || File.Exists(text + ".bak"))
		{
			try
			{
				value = ReadBest(text);
			}
			catch (Exception ex)
			{
				try
				{
					value = ReadBest(text + ".bak");
					Plugin.Logger.LogWarning((object)"[History] 已从备份恢复最佳记录");
				}
				catch
				{
					_bestWritable = false;
					_archiveError = ex.Message;
					Plugin.Logger.LogWarning((object)("[History] 保留无法读取的最佳记录库：" + ex.Message));
				}
			}
		}
		Volatile.Write(ref _best, value);
		PlayHistoryLedger playHistoryLedger = new PlayHistoryLedger();
		try
		{
			if (File.Exists(FilePath))
			{
				using JsonDocument jsonDocument = JsonDocument.Parse(RatingRepository.ReadSnapshotText(FilePath));
				if (jsonDocument.RootElement.GetProperty("version").GetInt32() != 1)
				{
					throw new InvalidDataException("Unsupported play history version");
				}
				foreach (JsonElement item in jsonDocument.RootElement.GetProperty("plays").EnumerateArray())
				{
					playHistoryLedger.Observe(item.Deserialize<DetailedPlay>(AppearanceStore.JsonOptions));
				}
			}
		}
		catch (Exception ex2)
		{
			_writable = false;
			_recentError = ex2.Message;
			Plugin.Logger.LogWarning((object)("[History] 保留无法读取的历史文件：" + ex2.Message));
		}
		Dictionary<ChartId, PlayHistoryChart> dictionary = playHistoryLedger.Snapshot();
		MergeBest(dictionary);
		Volatile.Write(ref _current, dictionary);
		Interlocked.Increment(ref _revision);
		QueueSave();
	}

	private static Dictionary<ChartId, DetailedPlay> ReadBest(string path)
	{
		using JsonDocument jsonDocument = JsonDocument.Parse(RatingRepository.ReadSnapshotText(path));
		if (jsonDocument.RootElement.GetProperty("version").GetInt32() != 1)
		{
			throw new InvalidDataException("Unsupported best archive version");
		}
		Dictionary<ChartId, DetailedPlay> dictionary = new Dictionary<ChartId, DetailedPlay>();
		foreach (JsonElement item in jsonDocument.RootElement.GetProperty("plays").EnumerateArray())
		{
			DetailedPlay detailedPlay = item.Deserialize<DetailedPlay>(AppearanceStore.JsonOptions);
			if (detailedPlay == null || !detailedPlay.Chart.IsValid)
			{
				throw new InvalidDataException("Invalid archived chart");
			}
			dictionary.TryGetValue(detailedPlay.Chart, out var value);
			if (PlayHistoryLedger.IsBetter(detailedPlay, value))
			{
				dictionary[detailedPlay.Chart] = detailedPlay;
			}
		}
		return dictionary;
	}

	private static void MergeBest(Dictionary<ChartId, PlayHistoryChart> recent)
	{
		Dictionary<ChartId, DetailedPlay> dictionary = Volatile.Read(ref _best);
		Dictionary<ChartId, DetailedPlay> dictionary2 = null;
		foreach (KeyValuePair<ChartId, PlayHistoryChart> item in recent)
		{
			dictionary.TryGetValue(item.Key, out var value);
			if (PlayHistoryLedger.IsBetter(item.Value.Best, value))
			{
				if (dictionary2 == null)
				{
					dictionary2 = new Dictionary<ChartId, DetailedPlay>(dictionary);
				}
				dictionary2[item.Key] = item.Value.Best;
			}
		}
		if (dictionary2 != null)
		{
			Volatile.Write(ref _best, dictionary2);
		}
	}

	internal static void Publish(PlayHistoryLedger ledger)
	{
		if (ledger != _published || ledger.Revision != _publishedRevision)
		{
			_published = ledger;
			_publishedRevision = ledger.Revision;
			Dictionary<ChartId, PlayHistoryChart> dictionary = ledger.Snapshot();
			MergeBest(dictionary);
			Volatile.Write(ref _current, dictionary);
			Interlocked.Increment(ref _revision);
			QueueSave();
		}
	}

	private static void QueueSave()
	{
		if (!_writable && !_bestWritable)
		{
			return;
		}
		lock (DiskGate)
		{
			_pending = new PendingSave(Volatile.Read(ref _current), Volatile.Read(ref _best), _root);
			if (!_writing)
			{
				_writing = true;
				ThreadPool.QueueUserWorkItem((object? _) =>
				{
					WritePending();
				});
			}
		}
	}

	internal static void RetrySave()
	{
		if (LastSaveError != null && Environment.TickCount64 >= _nextRetry)
		{
			_nextRetry = Environment.TickCount64 + 5000;
			QueueSave();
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
					_writing = false;
					Monitor.PulseAll(DiskGate);
					break;
				}
			}
			if (_bestWritable)
			{
				try
				{
					string text = Path.Combine(pending.Root, "play-best.json");
					string text2 = JsonSerializer.Serialize(new
					{
						version = 1,
						plays = pending.Best.Values
					}, DiskJson);
					PresentationState.WaitForIdle();
					if (!File.Exists(text) || RatingRepository.ReadSnapshotText(text) != text2)
					{
						if (File.Exists(text))
						{
							try
							{
								ReadBest(text);
								RatingRepository.AtomicWrite(text + ".bak", RatingRepository.ReadSnapshotText(text));
							}
							catch (JsonException)
							{
							}
							catch (InvalidDataException)
							{
							}
							catch (KeyNotFoundException)
							{
							}
							catch (InvalidOperationException)
							{
							}
							catch (FormatException)
							{
							}
							catch (OverflowException)
							{
							}
						}
						RatingRepository.AtomicWrite(text, text2);
					}
					if (!File.Exists(text + ".bak") || RatingRepository.ReadSnapshotText(text + ".bak") != text2)
					{
						RatingRepository.AtomicWrite(text + ".bak", text2);
					}
					_archiveError = null;
				}
				catch (Exception ex7)
				{
					_archiveError = ex7.Message;
					Plugin.Logger.LogWarning((object)("[History] 最佳记录保存失败：" + ex7.Message));
				}
			}
			if (_writable)
			{
				try
				{
					string content = JsonSerializer.Serialize(new
					{
						version = 1,
						plays = DiskRows(pending.Recent)
					}, DiskJson);
					PresentationState.WaitForIdle();
					RatingRepository.AtomicWrite(Path.Combine(pending.Root, "play-history.json"), content);
					_recentError = null;
				}
				catch (Exception ex8)
				{
					_recentError = ex8.Message;
					Plugin.Logger.LogWarning((object)("[History] 游玩详情保存失败：" + ex8.Message));
				}
			}
		}
	}

	internal static bool Flush(int milliseconds)
	{
		long num = Environment.TickCount64 + milliseconds;
		lock (DiskGate)
		{
			while (_writing)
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

	internal static IEnumerable<DetailedPlay> ArchivedBests()
	{
		return Volatile.Read(ref _best).Values;
	}

	internal static object View(string songId, string difficulty, int offset, AppearanceTheme theme)
	{
		ChartId key = new ChartId(songId, difficulty);
		if (!key.IsValid || !StoryProgress.Known(songId))
		{
			throw new InvalidDataException("该曲目暂无可用记录");
		}
		Volatile.Read(ref _current).TryGetValue(key, out var value);
		Volatile.Read(ref _best).TryGetValue(key, out var value2);
		DetailedPlay[] array = (from p in Enumerate(value)
			orderby p.Timestamp descending, p.Score descending
			select p).ToArray();
		offset = Math.Clamp(offset, 0, Math.Max(0, (array.Length - 1) / 30 * 30));
		RatingRepository.Constants.TryGetValue(key.StorageKey, out var constant);
		ChartRating chartRating;
		lock (RatingRepository.Gate)
		{
			chartRating = Plugin.ChartRatings.FirstOrDefault((ChartRating c) => c.SongId == songId && c.Difficulty == difficulty);
		}
		string baseName = SongInfoCache.GetBaseName(songId);
		return new
		{
			songId = songId,
			difficulty = difficulty,
			constant = constant,
			title = SongLocalization.Title(songId, baseName, SongInfoCache.GetName(songId), theme.State.TitleLanguage),
			artist = SongInfoCache.GetArtist(songId),
			total = array.Length,
			offset = offset,
			pageSize = 30,
			revision = Revision,
			saveError = (LastSaveError != null),
			bestPlay = Row(value2),
			bestMatchesAggregate = (value2 != null && (chartRating == null || value2.Score >= chartRating.Score)),
			best = ((chartRating == null) ? null : new
			{
				score = chartRating.Score,
				dive = chartRating.PaceValue,
				rating = chartRating.Rating,
				isClear = chartRating.IsClear,
				isFC = chartRating.IsFC,
				isPM = chartRating.IsPM
			}),
			difficulties = new string[4] { "Minimal", "Evolved", "Ultimate", "Forbidden" }.Where((string d) => RatingRepository.Constants.ContainsKey(songId + "|" + d)).ToArray(),
			plays = array.Skip(offset).Take(30).Select(Row)
				.ToArray()
		};
		object Row(DetailedPlay p)
		{
			if (!(p == null))
			{
				return new
				{
					play = p,
					judgements = p.Judgements,
					hasJudgements = (p.Judgements.Total > 0),
					grade = ChartBadge.Grade(p.Score),
					rating = ((constant > 0.0) ? new double?(RatingPolicy.Evaluate(constant, p.Score, p.Dive)) : ((double?)null))
				};
			}
			return null;
		}
	}
}
