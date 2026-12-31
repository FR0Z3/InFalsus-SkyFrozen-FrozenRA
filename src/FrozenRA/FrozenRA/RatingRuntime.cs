using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using FrozenRA.Core;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystem.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using _K;
using ifapp.Game;
using ifapp.Game.Common;
using ifapp.Game.Data;
using ifapp.Game.Scenes;

namespace FrozenRA;

public sealed class RatingRuntime : MonoBehaviour
{
	private GameResultsV4 _source;

	private ScoreLedger _ledger = new ScoreLedger();

	private PlayHistoryLedger _playHistory = new PlayHistoryLedger();

	private int _cursor;

	private int _count;

	private int _constantRevision = -1;

	private long _sourceVersion = long.MinValue;

	private long _nextPoll;

	private long _nextConfig;

	private long _nextLocate;

	private long _nextScene;

	private int _sceneStamp;

	private int _locateRetries;

	private bool _scanning;

	private bool _confirmed;

	private bool _catalogLoaded;

	private bool _wasPlaying;

	private ResultsScene _results;

	private SongSelectScene _selection;

	private DateTime _nextWarning;

	private readonly HotkeyTracker _keys = new HotkeyTracker();

	private readonly System.Collections.Generic.Dictionary<ushort, string> _songIds = new System.Collections.Generic.Dictionary<ushort, string>();

	private static readonly Func<int, bool> KeyDown = (int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

	private static readonly uint ProcessId = (uint)Environment.ProcessId;

	private long _nextStory;

	private DateTime _nextStoryWarning;

	[DllImport("user32.dll")]
	private static extern short GetAsyncKeyState(int key);

	[DllImport("user32.dll")]
	private static extern IntPtr GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

	public RatingRuntime(IntPtr pointer)
		: base(pointer)
	{
	}

	public void Update()
	{
		long tickCount = Environment.TickCount64;
		try
		{
			if (tickCount >= _nextScene)
			{
				_nextScene = tickCount + 100;
				ObserveScenes(tickCount);
			}
			int num = _keys.Update(AppearanceStore.Current.Hotkeys, focused: true, KeyDown);
			if (num != 0)
			{
				GetWindowThreadProcessId(GetForegroundWindow(), out var processId);
				if (processId != ProcessId)
				{
					num = 0;
				}
			}
			if ((num & 1) != 0)
			{
				AppearanceHost.OpenEditor();
			}
			if ((num & 2) != 0)
			{
				Plugin.OverlayManuallyHidden = !Plugin.OverlayManuallyHidden;
			}
			if ((num & 4) != 0)
			{
				Plugin.QueueExport();
			}
			if (PresentationState.Gameplay)
			{
				_wasPlaying = true;
				return;
			}
			if (_wasPlaying)
			{
				_wasPlaying = false;
				_nextPoll = 0L;
				_nextConfig = 0L;
				_nextStory = 0L;
			}
			ReadStoryProgress(tickCount);
			if (tickCount >= _nextConfig)
			{
				_nextConfig = tickCount + 1000;
				AppearanceStore.Poll();
				if (RatingRepository.ReloadConstants() && _confirmed && !_scanning)
				{
					RatingRepository.PublishGame(_ledger, announce: false);
				}
			}
			if (_scanning)
			{
				ReadChunk();
			}
			else if (tickCount >= _nextPoll)
			{
				_nextPoll = tickCount + 250;
				BeginRead();
			}
		}
		catch (Exception ex)
		{
			_scanning = false;
			_sourceVersion = long.MinValue;
			_nextPoll = tickCount + 1000;
			if (DateTime.UtcNow >= _nextWarning)
			{
				_nextWarning = DateTime.UtcNow.AddSeconds(10.0);
				Plugin.Logger.LogWarning((object)("[Runtime] 等待游戏数据：" + ex.GetType().Name + ": " + ex.Message));
			}
		}
	}

	[HideFromIl2Cpp]
	private void ObserveScenes(long now)
	{
		//IL_0038: Unknown result type (might be due to invalid IL or missing references)
		//IL_003e: Invalid comparison between Unknown and I4
		//IL_013e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0144: Invalid comparison between Unknown and I4
		//IL_007a: Unknown result type (might be due to invalid IL or missing references)
		//IL_007f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0087: Unknown result type (might be due to invalid IL or missing references)
		GameScene xn = GameScene._QL;
		bool flag = (UnityEngine.Object)(object)xn != (UnityEngine.Object)null && ((Behaviour)xn).isActiveAndEnabled;
		bool flag2 = ((UnityEngine.Object)(object)_results != (UnityEngine.Object)null && ((Behaviour)_results).isActiveAndEnabled) || (flag && (int)xn._Em == 4);
		if (flag && !flag2)
		{
			PresentationState.Observe(playing: true, results: false, selecting: false);
			return;
		}
		if (now >= _nextLocate)
		{
			_nextLocate = now + 250;
			int num = 17;
			for (int i = 0; i < SceneManager.sceneCount; i++)
			{
				Scene sceneAt = SceneManager.GetSceneAt(i);
				num = num * 31 + (int)sceneAt.handle.GetRawData() * 2 + (sceneAt.isLoaded ? 1 : 0);
			}
			if (num != _sceneStamp)
			{
				_sceneStamp = num;
				_results = null;
				_selection = null;
				_locateRetries = 4;
			}
			if (_locateRetries > 0)
			{
				_locateRetries--;
				if ((UnityEngine.Object)(object)_results == (UnityEngine.Object)null)
				{
					_results = UnityEngine.Object.FindObjectOfType<ResultsScene>(true);
				}
				if ((UnityEngine.Object)(object)_selection == (UnityEngine.Object)null)
				{
					_selection = UnityEngine.Object.FindObjectOfType<SongSelectScene>(true);
				}
			}
		}
		flag2 = ((UnityEngine.Object)(object)_results != (UnityEngine.Object)null && ((Behaviour)_results).isActiveAndEnabled) || (flag && (int)xn._Em == 4);
		PresentationState.Observe(flag, flag2, (UnityEngine.Object)(object)_selection != (UnityEngine.Object)null && ((Behaviour)_selection).isActiveAndEnabled);
	}

	[HideFromIl2Cpp]
	private void BeginRead()
	{
		//IL_0093: Unknown result type (might be due to invalid IL or missing references)
		//IL_0098: Unknown result type (might be due to invalid IL or missing references)
		//IL_00da: Unknown result type (might be due to invalid IL or missing references)
		//IL_00df: Unknown result type (might be due to invalid IL or missing references)
		//IL_022f: Unknown result type (might be due to invalid IL or missing references)
		PlayHistoryStore.RetrySave();
		RatingRepository.RetrySave();
		CollectibleArchive.RetrySave();
		_l._qI cEb = _l._qI._gOb;
		if (cEb == null)
		{
			return;
		}
		GameResultsV4 val = cEb._oAb();
		if (val == null)
		{
			return;
		}
		if (!_catalogLoaded)
		{
			DataAccess val2 = cEb._pAb();
			SongData val3 = ((val2 != null) ? val2.SongData : null);
			if ((UnityEngine.Object)(object)val3 != (UnityEngine.Object)null)
			{
				System.Collections.Generic.List<(ChartId, int)> list = new System.Collections.Generic.List<(ChartId, int)>();
				Il2CppReferenceArray<SongInfo> allSongInfo = val3.allSongInfo;
				if (allSongInfo != null)
				{
					for (int i = 0; i < ((Il2CppArrayBase<SongInfo>)(object)allSongInfo).Length; i++)
					{
						SongInfo val4 = ((Il2CppArrayBase<SongInfo>)(object)allSongInfo)[i];
						if (val4 == null)
						{
							continue;
						}
						Il2CppReferenceArray<SongChartInfo> chartInfos = val4.ChartInfos;
						if (chartInfos == null)
						{
							continue;
						}
						string songId = val4.Id.Value.ToString(CultureInfo.InvariantCulture);
						for (int j = 0; j < ((Il2CppArrayBase<SongChartInfo>)(object)chartInfos).Length; j++)
						{
							if (((Il2CppArrayBase<SongChartInfo>)(object)chartInfos)[j] != null && ((Il2CppArrayBase<SongChartInfo>)(object)chartInfos)[j].Available)
							{
								list.Add((new ChartId(songId, ((object)((Il2CppArrayBase<SongChartInfo>)(object)chartInfos)[j].Difficulty/*cast due to constrained. prefix*/).ToString()), ((Il2CppArrayBase<SongChartInfo>)(object)chartInfos)[j].Rating));
							}
						}
					}
				}
				RatingRepository.AddMissingConstants(list);
				_catalogLoaded = true;
			}
		}
		long updateId = val.GetUpdateId();
		int num = val.history?.Length ?? 0;
		bool flag = _source == null || ((Il2CppObjectBase)_source).Pointer != ((Il2CppObjectBase)val).Pointer;
		if (!flag && updateId == _sourceVersion && num == _count && _constantRevision == RatingRepository.ConstantRevision)
		{
			return;
		}
		bool num2 = flag || num < _count || (num == _count && updateId != _sourceVersion);
		_source = val;
		_sourceVersion = updateId;
		if (num2)
		{
			_ledger = new ScoreLedger();
			_playHistory = new PlayHistoryLedger();
			_cursor = 0;
		}
		else
		{
			_cursor = _count;
		}
		_count = num;
		_scanning = true;
		Il2CppSystem.Collections.Generic.Dictionary<GameResultKey, GameResultV4> highscores = val.highscores;
		if (highscores != null)
		{
			Il2CppSystem.Collections.Generic.Dictionary<GameResultKey, GameResultV4>.Enumerator enumerator = highscores.GetEnumerator();
			try
			{
				while (enumerator.MoveNext())
				{
					Observe(enumerator.Current.Value, detailed: false);
				}
			}
			finally
			{
				enumerator.Dispose();
			}
		}
		ReadChunk();
	}

	[HideFromIl2Cpp]
	private void ReadChunk()
	{
		//IL_0078: Unknown result type (might be due to invalid IL or missing references)
		UnorderedListVal<GameResultV4> history = _source.history;
		if (history == null)
		{
			FinishRead();
			return;
		}
		Il2CppArrayBase<GameResultV4> rawBuffer = history.RawBuffer;
		int num = Math.Min(_count, history.Length);
		if (rawBuffer == null || rawBuffer.Length < num)
		{
			throw new InvalidOperationException("游戏历史缓冲区尚未准备完成");
		}
		long timestamp = Stopwatch.GetTimestamp();
		int num2 = Math.Min(num, _cursor + 512);
		while (_cursor < num2)
		{
			Observe(rawBuffer[_cursor++]);
			if ((double)(Stopwatch.GetTimestamp() - timestamp) * 1000.0 / (double)Stopwatch.Frequency >= 2.0)
			{
				break;
			}
		}
		if (_cursor >= num)
		{
			FinishRead();
		}
	}

	[HideFromIl2Cpp]
	private void Observe(GameResultV4 value, bool detailed = true)
	{
		//IL_0006: Unknown result type (might be due to invalid IL or missing references)
		//IL_0007: Unknown result type (might be due to invalid IL or missing references)
		//IL_0048: Unknown result type (might be due to invalid IL or missing references)
		//IL_0049: Unknown result type (might be due to invalid IL or missing references)
		//IL_004e: Unknown result type (might be due to invalid IL or missing references)
		//IL_004f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0051: Unknown result type (might be due to invalid IL or missing references)
		//IL_0067: Expected I4, but got Unknown
		//IL_0020: Unknown result type (might be due to invalid IL or missing references)
		//IL_0021: Unknown result type (might be due to invalid IL or missing references)
		//IL_0067: Unknown result type (might be due to invalid IL or missing references)
		//IL_0069: Invalid comparison between Unknown and I4
		//IL_012b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0131: Unknown result type (might be due to invalid IL or missing references)
		//IL_0137: Unknown result type (might be due to invalid IL or missing references)
		//IL_0138: Unknown result type (might be due to invalid IL or missing references)
		//IL_013e: Invalid comparison between Unknown and I4
		//IL_00a3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00af: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b6: Invalid comparison between Unknown and I4
		//IL_0140: Unknown result type (might be due to invalid IL or missing references)
		//IL_0141: Unknown result type (might be due to invalid IL or missing references)
		//IL_0147: Invalid comparison between Unknown and I4
		//IL_00b8: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00bf: Invalid comparison between Unknown and I4
		//IL_014f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0150: Unknown result type (might be due to invalid IL or missing references)
		//IL_0156: Invalid comparison between Unknown and I4
		//IL_015b: Unknown result type (might be due to invalid IL or missing references)
		//IL_015c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0162: Invalid comparison between Unknown and I4
		//IL_00c7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c8: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ce: Invalid comparison between Unknown and I4
		//IL_00d3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00da: Invalid comparison between Unknown and I4
		//IL_00dc: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e2: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e8: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00fe: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ff: Unknown result type (might be due to invalid IL or missing references)
		//IL_0109: Unknown result type (might be due to invalid IL or missing references)
		//IL_010a: Unknown result type (might be due to invalid IL or missing references)
		if (!_songIds.TryGetValue(value.SongId.Value, out var value2))
		{
			value2 = (_songIds[value.SongId.Value] = value.SongId.Value.ToString(CultureInfo.InvariantCulture));
		}
		ChartDifficultyFlag difficulty = value.Difficulty;
		string text2;
		switch ((int)difficulty - 1)
		{
		default:
			if ((int)difficulty != 8)
			{
				goto case 2;
			}
			text2 = "Forbidden";
			break;
		case 0:
			text2 = "Minimal";
			break;
		case 1:
			text2 = "Evolved";
			break;
		case 3:
			text2 = "Ultimate";
			break;
		case 2:
			text2 = "";
			break;
		}
		string difficulty2 = text2;
		if (detailed)
		{
			_playHistory.Observe(new DetailedPlay(value2, difficulty2, value.PlayerScore, value.CalculatedPaceValue, (int)value.Lamp == 2 || (int)value.CalculatedResultClear >= 2, (int)value.CalculatedResultClear >= 3, (int)value.CalculatedResultClear == 4, value.SecondsSinceEpochUtc, value.MaxCombo, Judgements(value.TapCounts), Judgements(value.HoldCounts), Judgements(value.SkyAreaCounts), Judgements(value.FlickCounts)));
		}
		_ledger.Observe(new PlayRecord(new ChartId(value2, difficulty2), value.PlayerScore, value.CalculatedPaceValue, (int)value.Lamp == 2 || (int)value.CalculatedResultClear >= 2, (int)value.CalculatedResultClear >= 3, (int)value.CalculatedResultClear == 4));
	}

	[HideFromIl2Cpp]
	private static PlayJudgements Judgements(JudgementTypeCount value)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Unknown result type (might be due to invalid IL or missing references)
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0012: Unknown result type (might be due to invalid IL or missing references)
		//IL_0018: Unknown result type (might be due to invalid IL or missing references)
		//IL_001e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0024: Unknown result type (might be due to invalid IL or missing references)
		return new PlayJudgements(value.Shiny, value.PerfectEarly, value.PerfectLate, value.NearEarly, value.NearLate, value.Miss, value.None);
	}

	[HideFromIl2Cpp]
	private void FinishRead()
	{
		_scanning = false;
		_constantRevision = RatingRepository.ConstantRevision;
		RatingRepository.PublishGame(_ledger, _confirmed && PresentationState.AtResults);
		PlayHistoryStore.Publish(_playHistory);
		if (!_confirmed)
		{
			Plugin.Logger.LogInfo((object)("[Scores] 游戏成绩已校验：" + _ledger.Count + " 张谱面，PTT " + Plugin.PlayerRating.ToString("F6", CultureInfo.InvariantCulture)));
		}
		_confirmed = true;
	}

	public void OnApplicationQuit()
	{
		PresentationState.Shutdown();
		DesktopOverlay.Stop();
		AppearanceHost.Stop();
		RatingRepository.Flush(1500);
		PlayHistoryStore.Flush(1500);
		CollectibleArchive.Flush(1500);
	}

	public void OnDestroy()
	{
		PresentationState.Shutdown();
		DesktopOverlay.Stop();
	}

	[HideFromIl2Cpp]
	private void ReadStoryProgress(long now)
	{
		//IL_0077: Unknown result type (might be due to invalid IL or missing references)
		//IL_007c: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cc: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d1: Unknown result type (might be due to invalid IL or missing references)
		if (now < _nextStory)
		{
			return;
		}
		_nextStory = now + 5000;
		try
		{
			_l._qI cEb = _l._qI._gOb;
			object obj;
			if (cEb == null)
			{
				obj = null;
			}
			else
			{
				DataAccess val = cEb._pAb();
				obj = ((val != null) ? val.PackData : null);
			}
			PackData val2 = (PackData)obj;
			if (((val2 != null) ? val2.PackInfo : null) == null)
			{
				StoryProgress.Reset();
				return;
			}
			Il2CppSystem.Collections.Generic.List<SongId> val3 = new Il2CppSystem.Collections.Generic.List<SongId>();
			cEb._Vbb(((Il2CppObjectBase)val3).Cast<Il2CppSystem.Collections.Generic.ICollection<SongId>>());
			System.Collections.Generic.List<string> list = new System.Collections.Generic.List<string>(val3.Count);
			for (int i = 0; i < val3.Count; i++)
			{
				list.Add(val3[i].Value.ToString(CultureInfo.InvariantCulture));
			}
			System.Collections.Generic.List<string> list2 = new System.Collections.Generic.List<string>();
			Il2CppReferenceArray<PackInfo> packInfo = val2.PackInfo;
			int num = default;
			for (int j = 0; j < ((Il2CppArrayBase<PackInfo>)(object)packInfo).Length; j++)
			{
				if (((Il2CppArrayBase<PackInfo>)(object)packInfo)[j] != null)
				{
					PackId id = ((Il2CppArrayBase<PackInfo>)(object)packInfo)[j].Id;
					if (val2._kxA(ref id, out num) && num >= 0 && cEb._eBb(num))
					{
						list2.Add(id.Value.ToString(CultureInfo.InvariantCulture));
					}
				}
			}
			StoryProgress.Snapshot current = StoryProgress.Current;
			StoryProgress.Publish(list, list2);
			if (current != StoryProgress.Current)
			{
				CollectibleArchive.Reconcile();
			}
		}
		catch (Exception ex)
		{
			StoryProgress.Reset();
			if (DateTime.UtcNow >= _nextStoryWarning)
			{
				_nextStoryWarning = DateTime.UtcNow.AddSeconds(30.0);
				Plugin.Logger.LogWarning((object)("[Collections] 等待剧情解锁状态：" + ex.GetType().Name));
			}
		}
	}
}
