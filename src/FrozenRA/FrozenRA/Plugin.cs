using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;

namespace FrozenRA;

[BepInPlugin("com.frozen.frozenra", "FrozenRA", "1.2.1")]
public sealed class Plugin : BasePlugin
{
	internal static ManualLogSource Logger;

	private static readonly object ExportGate = new object();

	private static int _exportRequested;

	public static string PlayerName = "Player";

	public static string RatingDeltaText = "";

	public static double PlayerRating;

	public static List<ChartRating> ChartRatings = new List<ChartRating>();

	public static volatile bool FirstRatingReady;

	public static volatile bool OverlayManuallyHidden;

	public static volatile bool HasRatingDelta;

	public static DateTime RatingDeltaVisibleAt = DateTime.MinValue;

	internal static object RatingDataGate => RatingRepository.Gate;

	public override void Load()
	{
		Logger = ((BasePlugin)this).Log;
		string text = Path.Combine(Paths.ConfigPath, "FrozenRA");
		try
		{
			string text2 = PackagedDefaults.Apply(text, Path.GetDirectoryName(((object)this).GetType().Assembly.Location));
			if (text2 != null)
			{
				((BasePlugin)this).Log.LogInfo((object)text2);
			}
		}
		catch (Exception ex)
		{
			((BasePlugin)this).Log.LogWarning((object)("默认资源准备失败：" + ex.Message));
		}
		AppearanceStore.Initialize(text);
		PlayerName = AppearanceStore.Current.State.Name;
		SongInfoCache.LoadCatalog();
		RatingRepository.Initialize();
		AppearanceHost.Start();
		((BasePlugin)this).AddComponent<RatingRuntime>();
		((BasePlugin)this).AddComponent<RuntimeGameBridge>();
		((BasePlugin)this).AddComponent<InGameRatingOverlay>();
		DesktopOverlay.Start();
		((BasePlugin)this).Log.LogInfo((object)"FrozenRA 1.2.1 独立运行核心已启动；使用游戏成绩只读接口。");
	}

	public static void SetRatingDelta(double before, double after)
	{
		lock (RatingDataGate)
		{
			string text = RatingDeltaEffect.FormatChange(before, after);
			if (text.Length != 0)
			{
				RatingDeltaText = text;
				RatingDeltaVisibleAt = DateTime.MinValue;
				HasRatingDelta = true;
			}
		}
	}

	public static void ClearRatingDelta()
	{
		lock (RatingDataGate)
		{
			HasRatingDelta = false;
			RatingDeltaText = "";
			RatingDeltaVisibleAt = DateTime.MinValue;
		}
	}

	internal static void QueueExport()
	{
		if (Interlocked.CompareExchange(ref _exportRequested, 1, 0) != 0)
		{
			return;
		}
		if (PresentationState.Gameplay)
		{
			Logger.LogInfo((object)"[B30] 导出已排队，歌曲结束后生成图片。");
		}
		ThreadPool.QueueUserWorkItem((object? _) =>
		{
			try
			{
				PresentationState.WaitForIdle();
				ExportB30Image();
			}
			catch (Exception ex)
			{
				Logger.LogError((object)("B30 导出失败：" + ex.Message));
			}
			finally
			{
				Volatile.Write(ref _exportRequested, 0);
			}
		});
	}

	public static void ExportB30Image()
	{
		PresentationState.WaitForIdle();
		lock (ExportGate)
		{
			List<ChartRating> chartRatings;
			string name;
			double playerRating;
			lock (RatingDataGate)
			{
				chartRatings = ChartRatings;
				name = AppearanceStore.Current.State.Name;
				playerRating = PlayerRating;
			}
			AppearanceTheme current = AppearanceStore.Current;
			string text = B30ExportFiles.ResolveDirectory(current.ExportDirectory);
			Directory.CreateDirectory(text);
			bool b30Jackets = current.State.B30Jackets;
			string text2 = B30ExportFiles.CreatePath(text, b30Jackets);
			DateTimeOffset now = DateTimeOffset.Now;
			if (!AppearanceRenderer.ExportB30Snapshot(text2, name, playerRating, chartRatings, b30Jackets, now, current))
			{
				throw new IOException("图片写入未完成");
			}
			Logger.LogInfo((object)("B30 已导出：" + text2));
		}
	}
}
