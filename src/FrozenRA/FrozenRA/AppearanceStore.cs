using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace FrozenRA;

public static class AppearanceStore
{
	public static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		PropertyNameCaseInsensitive = true,
		WriteIndented = true
	};

	private static int _generation;

	private static readonly object Gate = new object();

	private static DateTime _lastWrite;

	public static string Root { get; private set; }

	public static string ThemePath => Path.Combine(Root, "appearance", "theme.json");

	public static AppearanceTheme Current { get; private set; } = new AppearanceTheme();

	public static int Generation => Volatile.Read(ref _generation);

	public static (AppearanceTheme Theme, int Generation) Snapshot()
	{
		lock (Gate)
		{
			return (Theme: Current, Generation: _generation);
		}
	}

	public static void Initialize(string root)
	{
		Root = Path.GetFullPath(root);
		Directory.CreateDirectory(Path.Combine(Root, "appearance", "assets"));
		AppearanceConfigMigration.Apply();
		if (!File.Exists(ThemePath))
		{
			Save(new AppearanceTheme());
		}
		else
		{
			Reload();
		}
	}

	public static string SafePath(string relative)
	{
		if (string.IsNullOrWhiteSpace(relative))
		{
			return null;
		}
		if (Path.IsPathRooted(relative))
		{
			throw new InvalidDataException("资源路径必须位于当前模组配置目录");
		}
		string fullPath = Path.GetFullPath(Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar)));
		if (!fullPath.StartsWith(Root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidDataException("资源路径超出模组配置目录");
		}
		return fullPath;
	}

	public static void Validate(AppearanceTheme theme)
	{
		if (theme == null || theme.Version != 1 || theme.State == null)
		{
			throw new InvalidDataException("外观配置格式错误");
		}
		theme.ExportDirectory = B30ExportFiles.NormalizeDirectory(theme.ExportDirectory);
		AppearanceTheme appearanceTheme = theme;
		string interfaceLanguage = theme.InterfaceLanguage;
		bool flag = ((interfaceLanguage == "ja" || interfaceLanguage == "en") ? true : false);
		appearanceTheme.InterfaceLanguage = (flag ? theme.InterfaceLanguage : "zh");
		theme.SongTitleId = (theme.SongTitleId ?? "").Trim();
		if (theme.SongTitleId.Length > 128)
		{
			throw new InvalidDataException("称号歌曲 ID 过长");
		}
		theme.SongTitleTier = ((theme.SongTitleTier == "rainbow") ? "rainbow" : "gold");
		theme.PackBackgroundId = (theme.PackBackgroundId ?? "").Trim();
		if (theme.PackBackgroundId.Length > 128)
		{
			throw new InvalidDataException("Invalid pack background ID");
		}
		appearanceTheme = theme;
		interfaceLanguage = theme.PackBackgroundTier;
		flag = ((interfaceLanguage == "flow" || interfaceLanguage == "prism") ? true : false);
		appearanceTheme.PackBackgroundTier = (flag ? theme.PackBackgroundTier : "static");
		theme.PackBackgroundVariant = ((theme.PackBackgroundVariant == "complete") ? "complete" : "base");
		appearanceTheme = theme;
		if (appearanceTheme.Hotkeys == null)
		{
			HotkeySettings hotkeySettings = (appearanceTheme.Hotkeys = new HotkeySettings());
		}
		HotkeyBinding.Validate(theme.Hotkeys);
		AppearanceState state = theme.State;
		UpgradeDefaultB30Layout(state);
		state.TitleLanguage = ((state.TitleLanguage == "en") ? "en" : "ja");
		if (!SupportedLayer(state.Selected))
		{
			state.Selected = "rating";
		}
		state.Name = (string.IsNullOrWhiteSpace(state.Name) ? "Player" : state.Name.Substring(0, Math.Min(state.Name.Length, 48)));
		string[] array = new string[2] { "overlay", "b30" };
		AppearanceState appearanceState;
		foreach (string text in array)
		{
			Dictionary<string, AppearanceLayer> dictionary = AppearanceState.DefaultLayers(text == "b30");
			Dictionary<string, AppearanceLayer> dictionary2 = ((text == "overlay") ? state.Overlay : state.B30);
			if (dictionary2 == null)
			{
				dictionary2 = dictionary;
			}
			RemoveUnsupportedLayers(dictionary2);
			foreach (string key in dictionary.Keys)
			{
				if (!dictionary2.TryGetValue(key, out var value) || value == null)
				{
					value = (dictionary2[key] = dictionary[key]);
				}
				value.X = Math.Clamp(double.IsFinite(value.X) ? value.X : 0.0, 0.0, 100.0);
				value.Y = Math.Clamp(double.IsFinite(value.Y) ? value.Y : 0.0, 0.0, 100.0);
				value.Scale = Math.Clamp(double.IsFinite(value.Scale) ? value.Scale : 100.0, 10.0, 400.0);
				value.Opacity = Math.Clamp(double.IsFinite(value.Opacity) ? value.Opacity : 100.0, 0.0, 100.0);
				value.FontSize = Math.Clamp(double.IsFinite(value.FontSize) ? value.FontSize : 0.0, 0.0, 400.0);
			}
			if (text == "overlay")
			{
				state.Overlay = dictionary2;
			}
			else
			{
				state.B30 = dictionary2;
			}
			appearanceState = state;
			if (appearanceState.Canvas == null)
			{
				Dictionary<string, AppearanceCanvas> dictionary3 = (appearanceState.Canvas = new Dictionary<string, AppearanceCanvas>());
			}
			if (!state.Canvas.TryGetValue(text, out var value2) || value2 == null)
			{
				value2 = (state.Canvas[text] = ((text == "overlay") ? new AppearanceCanvas
				{
					Width = 420,
					Height = 88
				} : AppearanceState.DefaultB30Canvas()));
			}
			value2.Width = Math.Clamp(value2.Width, (text == "overlay") ? 240 : 800, (text == "overlay") ? 2000 : 4096);
			value2.Height = Math.Clamp(value2.Height, (text == "overlay") ? 80 : 800, (text == "overlay") ? 700 : 4096);
			value2.PanelScale = Math.Clamp(value2.PanelScale, 25.0, 200.0);
			value2.TextScale = Math.Clamp(double.IsFinite(value2.TextScale) ? value2.TextScale : 100.0, 50.0, 200.0);
			value2.Columns = Math.Clamp(value2.Columns, 3, 6);
			value2.Gap = Math.Clamp(value2.Gap, 4, 60);
			value2.CardScale = Math.Clamp(value2.CardScale, 60.0, 140.0);
			value2.JacketGlow = Math.Clamp(double.IsFinite(value2.JacketGlow) ? value2.JacketGlow : 70.0, 0.0, 100.0);
			value2.B30Style = ((value2.B30Style == "arc") ? "arc" : "infalsus");
			value2.HeaderHeight = Math.Clamp(double.IsFinite(value2.HeaderHeight) ? value2.HeaderHeight : 17.0, (value2.B30Style == "arc") ? 6 : 12, 30.0);
			value2.BackgroundStyle = ((value2.BackgroundStyle == "infalsus") ? "infalsus" : "existing");
			value2.OverlayStyle = ((value2.OverlayStyle == "existing") ? "existing" : "infalsus");
			value2.ArtistScale = Math.Clamp(double.IsFinite(value2.ArtistScale) ? value2.ArtistScale : 125.0, 75.0, 175.0);
			value2.DifficultyScale = Math.Clamp(double.IsFinite(value2.DifficultyScale) ? value2.DifficultyScale : 125.0, 75.0, 175.0);
			value2.ScoreScale = Math.Clamp(double.IsFinite(value2.ScoreScale) ? value2.ScoreScale : 118.0, 75.0, 160.0);
			value2.ScreenX = Math.Clamp(value2.ScreenX, -3000, 3000);
			value2.ScreenY = Math.Clamp(value2.ScreenY, -2000, 2000);
		}
		appearanceState = state;
		if (appearanceState.B30Layouts == null)
		{
			Dictionary<string, AppearanceB30Layout> dictionary5 = (appearanceState.B30Layouts = new Dictionary<string, AppearanceB30Layout>());
		}
		foreach (AppearanceB30Layout value3 in state.B30Layouts.Values)
		{
			if (value3 != null)
			{
				RemoveUnsupportedLayers(value3.Layers);
			}
		}
		appearanceTheme = theme;
		if (appearanceTheme.Images == null)
		{
			Dictionary<string, AppearanceResource> dictionary7 = (appearanceTheme.Images = new Dictionary<string, AppearanceResource>());
		}
		appearanceTheme = theme;
		if (appearanceTheme.Fonts == null)
		{
			Dictionary<string, AppearanceResource> dictionary7 = (appearanceTheme.Fonts = new Dictionary<string, AppearanceResource>());
		}
		(string, string)[] array2 = new (string, string)[3]
		{
			("oxanium", "Oxanium"),
			("orbitron", "Orbitron"),
			("rajdhani", "Rajdhani")
		};
		for (int i = 0; i < array2.Length; i++)
		{
			(string, string) tuple = array2[i];
			string item = tuple.Item1;
			string item2 = tuple.Item2;
			string text2 = "appearance/builtin/fonts/" + item2 + "-Bold.ttf";
			if (!theme.Fonts.ContainsKey(item) && File.Exists(SafePath(text2)))
			{
				theme.Fonts[item] = new AppearanceResource
				{
					Id = item,
					File = text2,
					Name = item2 + " · " + ((item == "oxanium") ? "切角数字（推荐）" : ((item == "orbitron") ? "几何数字" : "紧凑数字"))
				};
			}
		}
		foreach (AppearanceResource value4 in theme.Images.Values)
		{
			SafePath(value4.File);
			SafePath(value4.OriginalFile);
		}
		foreach (AppearanceResource value5 in theme.Fonts.Values)
		{
			SafePath(value5.File);
		}
	}

	private static bool SupportedLayer(string key)
	{
		switch (key)
		{
		case "bg":
		case "art":
		case "name":
		case "rating":
		case "delta":
			return true;
		default:
			return false;
		}
	}

	private static void RemoveUnsupportedLayers(Dictionary<string, AppearanceLayer> layers)
	{
		if (layers == null)
		{
			return;
		}
		foreach (string item in new List<string>(layers.Keys))
		{
			if (!SupportedLayer(item))
			{
				layers.Remove(item);
			}
		}
	}

	private static void UpgradeDefaultB30Layout(AppearanceState state)
	{
		if (state.B30LayoutRevision >= 1)
		{
			return;
		}
		AppearanceState appearanceState = state;
		if (appearanceState.B30Layouts == null)
		{
			Dictionary<string, AppearanceB30Layout> dictionary = (appearanceState.B30Layouts = new Dictionary<string, AppearanceB30Layout>());
		}
		if (state.Canvas != null && state.Canvas.TryGetValue("b30", out var value) && value != null && value.B30Style == "infalsus" && value.Width == 2270 && value.Height == 1830 && value.Columns == 5 && value.Gap == 18 && value.HeaderHeight == 17.0 && state.B30 != null && LegacyLayer("name", 5.0, 17.0, 96.0) && LegacyLayer("rating", 49.0, 17.0, 128.0) && LegacyLayer("art", 82.0, 0.0, 0.0))
		{
			AppearanceB30Layout value2 = Copy(new AppearanceB30Layout
			{
				Layers = state.B30,
				Canvas = state.Canvas["b30"]
			});
			state.B30Layouts["infalsus"] = value2;
			if (state.B30Layouts.TryGetValue("arc", out var value3) && value3?.Canvas != null && value3.Layers != null)
			{
				AppearanceB30Layout appearanceB30Layout = Copy(value3);
				state.B30 = appearanceB30Layout.Layers;
				state.Canvas["b30"] = appearanceB30Layout.Canvas;
			}
			else
			{
				AppearanceB30Layout appearanceB30Layout2 = Copy(value2);
				AppearanceCanvas canvas = appearanceB30Layout2.Canvas;
				canvas.Width = 1800;
				canvas.Height = 3240;
				canvas.Columns = 3;
				canvas.Gap = 44;
				canvas.HeaderHeight = 8.0;
				if (canvas.CardColor == "#F1EDF9")
				{
					canvas.CardColor = "#F1F3FF";
				}
				AppearanceLayer appearanceLayer = appearanceB30Layout2.Layers["art"];
				appearanceLayer.X = 3.0;
				appearanceLayer.Y = 6.0;
				AppearanceLayer appearanceLayer2 = appearanceB30Layout2.Layers["name"];
				appearanceLayer2.X = 18.0;
				appearanceLayer2.Y = 17.0;
				appearanceLayer2.FontSize = 72.0;
				AppearanceLayer appearanceLayer3 = appearanceB30Layout2.Layers["rating"];
				appearanceLayer3.X = 68.0;
				appearanceLayer3.Y = 9.0;
				appearanceLayer3.FontSize = 48.0;
				state.B30 = appearanceB30Layout2.Layers;
				state.Canvas["b30"] = canvas;
			}
			state.Canvas["b30"].B30Style = "arc";
		}
		state.B30LayoutRevision = 1;
		static AppearanceB30Layout Copy(AppearanceB30Layout value4)
		{
			return JsonSerializer.Deserialize<AppearanceB30Layout>(JsonSerializer.Serialize(value4, JsonOptions), JsonOptions);
		}
		bool LegacyLayer(string key, double x, double y, double size)
		{
			if (state.B30.TryGetValue(key, out var value4) && value4 != null && value4.X == x && value4.Y == y && value4.FontSize == size)
			{
				return value4.Scale == 100.0;
			}
			return false;
		}
	}

	public static void Save(AppearanceTheme theme)
	{
		lock (Gate)
		{
			Validate(theme);
			string contents = JsonSerializer.Serialize(theme, JsonOptions);
			string text = ThemePath + ".tmp";
			File.WriteAllText(text, contents);
			if (File.Exists(ThemePath))
			{
				File.Copy(ThemePath, ThemePath + ".previous", overwrite: true);
			}
			File.Move(text, ThemePath, overwrite: true);
			Current = theme;
			_lastWrite = File.GetLastWriteTimeUtc(ThemePath);
			Interlocked.Increment(ref _generation);
		}
	}

	public static void Reload()
	{
		lock (Gate)
		{
			AppearanceTheme? appearanceTheme = JsonSerializer.Deserialize<AppearanceTheme>(File.ReadAllText(ThemePath), JsonOptions);
			Validate(appearanceTheme);
			Current = appearanceTheme;
			_lastWrite = File.GetLastWriteTimeUtc(ThemePath);
			Interlocked.Increment(ref _generation);
		}
	}

	public static void Poll()
	{
		if (File.Exists(ThemePath) && File.GetLastWriteTimeUtc(ThemePath) != _lastWrite)
		{
			try
			{
				Reload();
			}
			catch (Exception ex)
			{
				Plugin.Logger.LogWarning((object)("[Appearance] 配置读取失败，沿用上一次有效样式: " + ex.Message));
				_lastWrite = File.GetLastWriteTimeUtc(ThemePath);
			}
		}
	}

	public static string ImageFile(string target, AppearanceTheme theme)
	{
		string text = ((target == "art") ? theme.State.Art : theme.State.Bg);
		if (text == "gradient")
		{
			return null;
		}
		if (text == "custom")
		{
			if (!theme.Images.TryGetValue(target, out var value))
			{
				return null;
			}
			return SafePath(value.File);
		}
		if (target == "art" && text == "frozenra")
		{
			return SafePath("appearance/builtin/frozenra-art.png");
		}
		if (target == "art" && (text == "mirinae" || text == "reconnect" || string.IsNullOrEmpty(text)))
		{
			return SafePath("appearance/builtin/frozenra-art.png");
		}
		if (target == "bg" && text == "gradient")
		{
			return null;
		}
		if (target == "bg")
		{
			// Old built-in background keys referenced game artwork; use the neutral theme gradient.
			return null;
		}
		return null;
	}
}
