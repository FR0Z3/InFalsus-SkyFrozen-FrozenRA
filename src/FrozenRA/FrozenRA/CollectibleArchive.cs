using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace FrozenRA;

internal static class CollectibleArchive
{
	private sealed record TitleGrant(string SongId, string Tier);

	private sealed record BackgroundGrant(string PackId, string Tier);

	private sealed record Snapshot(HashSet<(string Id, string Tier)> Titles, HashSet<(string Id, string Tier)> Backgrounds);

	private sealed record PendingSave(Snapshot Data, string Root);

	private static Snapshot _current = new Snapshot(new HashSet<(string, string)>(), new HashSet<(string, string)>());

	private static readonly object Gate = new object();

	private static PendingSave _pending;

	private static PendingSave _lastRequested;

	private static bool _writing;

	private static bool _writable = true;

	private static long _revision;

	private static long _nextRetry;

	private static DateTime _nextWarning;

	internal static long Revision => Interlocked.Read(ref _revision);

	internal static string LastSaveError { get; private set; }

	internal static IEnumerable<(string Id, string Tier)> Titles => Volatile.Read(ref _current).Titles;

	internal static bool HasTitle(string id, string tier)
	{
		return Volatile.Read(ref _current).Titles.Contains((id, tier));
	}

	internal static bool HasBackground(string id, string tier)
	{
		return Volatile.Read(ref _current).Backgrounds.Contains((id, tier));
	}

	private static Snapshot Read(string path)
	{
		using JsonDocument jsonDocument = JsonDocument.Parse(RatingRepository.ReadSnapshotText(path));
		JsonElement rootElement = jsonDocument.RootElement;
		if (rootElement.GetProperty("version").GetInt32() != 1)
		{
			throw new InvalidDataException("Unsupported collectible archive version");
		}
		HashSet<(string, string)> hashSet = new HashSet<(string, string)>();
		HashSet<(string, string)> hashSet2 = new HashSet<(string, string)>();
		foreach (JsonElement item in rootElement.GetProperty("titles").EnumerateArray())
		{
			TitleGrant titleGrant = item.Deserialize<TitleGrant>(AppearanceStore.JsonOptions);
			bool flag = titleGrant == null || string.IsNullOrWhiteSpace(titleGrant.SongId);
			if (!flag)
			{
				string tier = titleGrant.Tier;
				bool flag2 = ((tier == "gold" || tier == "rainbow") ? true : false);
				flag = !flag2;
			}
			if (flag)
			{
				throw new InvalidDataException("Invalid title grant");
			}
			hashSet.Add((titleGrant.SongId, titleGrant.Tier));
		}
		foreach (JsonElement item2 in rootElement.GetProperty("backgrounds").EnumerateArray())
		{
			BackgroundGrant backgroundGrant = item2.Deserialize<BackgroundGrant>(AppearanceStore.JsonOptions);
			bool flag = backgroundGrant == null || string.IsNullOrWhiteSpace(backgroundGrant.PackId);
			if (!flag)
			{
				bool flag2;
				switch (backgroundGrant.Tier)
				{
				case "static":
				case "flow":
				case "prism":
					flag2 = true;
					break;
				default:
					flag2 = false;
					break;
				}
				flag = !flag2;
			}
			if (flag)
			{
				throw new InvalidDataException("Invalid background grant");
			}
			hashSet2.Add((backgroundGrant.PackId, backgroundGrant.Tier));
		}
		return new Snapshot(hashSet, hashSet2);
	}

	internal static void Initialize()
	{
		if (!Flush(5000))
		{
			lock (Gate)
			{
				if (_writing)
				{
					throw new IOException("Collectible writer is still active");
				}
			}
		}
		_writable = true;
		LastSaveError = null;
		_pending = null;
		_lastRequested = null;
		_nextRetry = 0L;
		string text = Path.Combine(AppearanceStore.Root, "collectibles.json");
		Snapshot snapshot = new Snapshot(new HashSet<(string, string)>(), new HashSet<(string, string)>());
		bool flag = false;
		if (File.Exists(text) || File.Exists(text + ".bak"))
		{
			try
			{
				snapshot = Read(text);
			}
			catch (Exception ex)
			{
				try
				{
					snapshot = Read(text + ".bak");
					flag = true;
					Plugin.Logger.LogWarning((object)"[Collections] 已从备份恢复收藏品解锁记录");
				}
				catch
				{
					_writable = false;
					LastSaveError = ex.Message;
					Plugin.Logger.LogWarning((object)("[Collections] 保留无法读取的收藏品档案：" + ex.Message));
				}
			}
		}
		Volatile.Write(ref _current, snapshot);
		Interlocked.Increment(ref _revision);
		if (flag)
		{
			QueueSave(snapshot);
		}
	}

	internal static void Reconcile()
	{
		try
		{
			ReconcileCore();
		}
		catch (Exception ex)
		{
			if (!(DateTime.UtcNow < _nextWarning))
			{
				_nextWarning = DateTime.UtcNow.AddSeconds(30.0);
				Plugin.Logger.LogWarning((object)("[Collections] 等待收藏品资料：" + ex.Message));
			}
		}
	}

	private static void ReconcileCore()
	{
		if (PresentationState.Gameplay || StoryProgress.Current == null)
		{
			return;
		}
		(string, string)[] array = SongTitles.Earned().ToArray();
		(string, string)[] array2 = PackBackgrounds.Earned().ToArray();
		Snapshot snapshot = null;
		lock (Gate)
		{
			Snapshot snapshot2 = Volatile.Read(ref _current);
			(string, string)[] array3 = array;
			for (int i = 0; i < array3.Length; i++)
			{
				(string, string) tuple = array3[i];
				if (!snapshot2.Titles.Contains((tuple.Item1, tuple.Item2)))
				{
					if ((object)snapshot == null)
					{
						snapshot = new Snapshot(new HashSet<(string, string)>(snapshot2.Titles), new HashSet<(string, string)>(snapshot2.Backgrounds));
					}
					snapshot.Titles.Add((tuple.Item1, tuple.Item2));
				}
			}
			array3 = array2;
			for (int i = 0; i < array3.Length; i++)
			{
				(string, string) tuple2 = array3[i];
				if (!snapshot2.Backgrounds.Contains((tuple2.Item1, tuple2.Item2)))
				{
					if ((object)snapshot == null)
					{
						snapshot = new Snapshot(new HashSet<(string, string)>(snapshot2.Titles), new HashSet<(string, string)>(snapshot2.Backgrounds));
					}
					snapshot.Backgrounds.Add((tuple2.Item1, tuple2.Item2));
				}
			}
			if (snapshot == null)
			{
				return;
			}
			Volatile.Write(ref _current, snapshot);
			Interlocked.Increment(ref _revision);
		}
		QueueSave(snapshot);
	}

	private static void QueueSave(Snapshot snapshot)
	{
		lock (Gate)
		{
			if (!_writable)
			{
				return;
			}
			_pending = (_lastRequested = new PendingSave(snapshot, AppearanceStore.Root));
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

	private static void WritePending()
	{
		while (true)
		{
			PresentationState.WaitForIdle();
			PendingSave pending;
			lock (Gate)
			{
				pending = _pending;
				_pending = null;
				if (pending == null)
				{
					_writing = false;
					Monitor.PulseAll(Gate);
					break;
				}
			}
			try
			{
				string content = JsonSerializer.Serialize(new
				{
					version = 1,
					titles = from x in pending.Data.Titles.OrderBy(((string Id, string Tier) x) => x.Id, StringComparer.Ordinal).ThenBy(((string Id, string Tier) x) => x.Tier, StringComparer.Ordinal)
						select new TitleGrant(x.Id, x.Tier),
					backgrounds = from x in pending.Data.Backgrounds.OrderBy(((string Id, string Tier) x) => x.Id, StringComparer.Ordinal).ThenBy(((string Id, string Tier) x) => x.Tier, StringComparer.Ordinal)
						select new BackgroundGrant(x.Id, x.Tier)
				}, AppearanceStore.JsonOptions);
				string text = Path.Combine(pending.Root, "collectibles.json");
				PresentationState.WaitForIdle();
				RatingRepository.AtomicWrite(text, content);
				PresentationState.WaitForIdle();
				RatingRepository.AtomicWrite(text + ".bak", content);
				LastSaveError = null;
			}
			catch (Exception ex)
			{
				LastSaveError = ex.Message;
				Plugin.Logger.LogWarning((object)("[Collections] 收藏品解锁记录保存失败：" + ex.Message));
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
		lock (Gate)
		{
			if (!_writing && !(_lastRequested == null))
			{
				_pending = _lastRequested;
				_writing = true;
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
		lock (Gate)
		{
			while (_writing)
			{
				int num2 = (int)Math.Max(0L, num - Environment.TickCount64);
				if (num2 == 0)
				{
					return false;
				}
				Monitor.Wait(Gate, num2);
			}
			return LastSaveError == null;
		}
	}
}
