using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace FrozenRA;

public static class AppearanceHost
{
	private delegate bool WindowVisitor(IntPtr window, IntPtr parameter);

	private sealed class RatingSnapshot
	{
		public readonly string Name;

		public readonly string Delta;

		public readonly double Rating;

		public readonly List<ChartRating> Charts;

		public RatingSnapshot()
		{
			lock (Plugin.RatingDataGate)
			{
				Name = Plugin.PlayerName;
				Rating = Plugin.PlayerRating;
				Delta = (Plugin.HasRatingDelta ? Plugin.RatingDeltaText : "");
				Charts = Plugin.ChartRatings ?? new List<ChartRating>();
			}
		}
	}

	private sealed class Request
	{
		public string Method;

		public string Path;

		public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		public byte[] Body;
	}

	private static readonly object Gate = new object();

	private static readonly object StartGate = new object();

	private static readonly object B30FileGate = new object();

	private static readonly object OverlayFileGate = new object();

	private static readonly object PreviewFileGate = new object();

	private static readonly object RecordsExportGate = new object();

	private static IntPtr _editorWindow;

	private static int _editorOpening;

	private static readonly JsonSerializerOptions NetworkJsonOptions = new JsonSerializerOptions(AppearanceStore.JsonOptions)
	{
		WriteIndented = false
	};

	private static TcpListener _listener;

	private static volatile bool _running;

	private static int _port;

	private static readonly string Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

	public static int Port => _port;

	internal static bool EditorOpen
	{
		get
		{
			if (_editorWindow != IntPtr.Zero && IsWindow(_editorWindow))
			{
				return true;
			}
			foreach (IntPtr window in EditorWindows())
			{
				_editorWindow = window;
				return true;
			}
			return false;
		}
	}

	public static string EditorUrl => "http://127.0.0.1:" + _port + "/?key=" + Token;

	[DllImport("user32.dll")]
	private static extern bool IsWindow(IntPtr window);

	[DllImport("user32.dll")]
	private static extern bool IsIconic(IntPtr window);

	[DllImport("user32.dll")]
	private static extern bool EnumWindows(WindowVisitor visitor, IntPtr parameter);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetWindowTextW(IntPtr window, StringBuilder text, int length);

	[DllImport("user32.dll")]
	private static extern bool ShowWindow(IntPtr window, int command);

	[DllImport("user32.dll")]
	private static extern bool SetForegroundWindow(IntPtr window);

	public static void OpenEditor()
	{
		try
		{
			Start();
			if (_editorWindow != IntPtr.Zero && IsWindow(_editorWindow))
			{
				ShowWindow(_editorWindow, IsIconic(_editorWindow) ? 9 : 5);
				SetForegroundWindow(_editorWindow);
			}
			else if (Interlocked.CompareExchange(ref _editorOpening, 1, 0) == 0)
			{
				HashSet<IntPtr> state = EditorWindows();
				string text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe");
				if (File.Exists(text))
				{
					Process.Start(new ProcessStartInfo(text)
					{
						UseShellExecute = false,
						ArgumentList = { "--app=" + EditorUrl }
					});
				}
				else
				{
					Process.Start(new ProcessStartInfo(EditorUrl)
					{
						UseShellExecute = true
					});
				}
				ThreadPool.QueueUserWorkItem(TrackEditorWindow, state);
				Plugin.Logger.LogInfo((object)"[Appearance] 外观编辑器已打开，保存后立即刷新游戏显示");
			}
		}
		catch (Exception ex)
		{
			Interlocked.Exchange(ref _editorOpening, 0);
			Plugin.Logger.LogError((object)("[Appearance] 编辑器启动失败: " + ex.Message));
		}
	}

	private static HashSet<IntPtr> EditorWindows()
	{
		HashSet<IntPtr> windows = new HashSet<IntPtr>();
		EnumWindows((IntPtr window, IntPtr parameter) =>
		{
			StringBuilder stringBuilder = new StringBuilder(160);
			GetWindowTextW(window, stringBuilder, stringBuilder.Capacity);
			if (IsEditorWindowTitle(stringBuilder.ToString()))
			{
				windows.Add(window);
			}
			return true;
		}, IntPtr.Zero);
		return windows;
	}

	internal static bool IsEditorWindowTitle(string title)
	{
		if (!title.StartsWith("FrozenRA 外观编辑器", StringComparison.Ordinal) && !title.StartsWith("FrozenRA 外観エディター", StringComparison.Ordinal))
		{
			return title.StartsWith("FrozenRA Appearance Editor", StringComparison.Ordinal);
		}
		return true;
	}

	private static void TrackEditorWindow(object state)
	{
		try
		{
			HashSet<IntPtr> hashSet = (HashSet<IntPtr>)state;
			for (int i = 0; i < 100; i++)
			{
				foreach (IntPtr item in EditorWindows())
				{
					if (!hashSet.Contains(item))
					{
						_editorWindow = item;
						return;
					}
				}
				Thread.Sleep(50);
			}
		}
		finally
		{
			Interlocked.Exchange(ref _editorOpening, 0);
		}
	}

	public static void Start()
	{
		lock (StartGate)
		{
			if (_listener != null)
			{
				return;
			}
			for (int i = 53187; i < 53197; i++)
			{
				try
				{
					TcpListener tcpListener = new TcpListener(IPAddress.Loopback, i);
					tcpListener.Start();
					_listener = tcpListener;
					_port = i;
				}
				catch (SocketException)
				{
					continue;
				}
				break;
			}
			if (_listener == null)
			{
				throw new IOException("本地编辑器端口暂时不可用");
			}
			_running = true;
			TcpListener activeListener = _listener;
			Thread thread = new Thread(() =>
			{
				while (_running && _listener == activeListener)
				{
					try
					{
						TcpClient state = activeListener.AcceptTcpClient();
						ThreadPool.QueueUserWorkItem(HandleClient, state);
					}
					catch (Exception ex2)
					{
						if (!_running || _listener != activeListener)
						{
							break;
						}
						Plugin.Logger.LogWarning((object)("[Appearance] 编辑器连接: " + ex2.Message));
						Thread.Sleep(500);
					}
				}
			});
			thread.IsBackground = true;
			thread.Name = "FrozenRA Appearance Editor";
			thread.Start();
			Plugin.Logger.LogInfo((object)"[Appearance] F5 打开外观编辑器 · F6 显示/隐藏 · F7 导出 B30 到所选文件夹");
		}
	}

	private static void HandleClient(object state)
	{
		Handle((TcpClient)state);
	}

	public static void Stop()
	{
		lock (StartGate)
		{
			_running = false;
			_listener?.Stop();
			_listener = null;
		}
	}

	private static Request ReadRequest(Stream stream)
	{
		List<byte> list = new List<byte>();
		int num;
		while ((num = stream.ReadByte()) >= 0)
		{
			list.Add((byte)num);
			if (list.Count > 16384)
			{
				throw new InvalidDataException("请求头过长");
			}
			int count = list.Count;
			if (count >= 4 && list[count - 4] == 13 && list[count - 3] == 10 && list[count - 2] == 13 && list[count - 1] == 10)
			{
				break;
			}
		}
		string[] array = Encoding.ASCII.GetString(list.ToArray()).Split("\r\n");
		string[] array2 = array[0].Split(' ');
		if (array2.Length < 2)
		{
			throw new InvalidDataException("请求格式错误");
		}
		Request request = new Request
		{
			Method = array2[0],
			Path = array2[1]
		};
		foreach (string item in array.Skip(1))
		{
			int num2 = item.IndexOf(':');
			if (num2 > 0)
			{
				Dictionary<string, string> headers = request.Headers;
				string key = item.Substring(0, num2).Trim();
				string text = item;
				int num3 = num2 + 1;
				headers[key] = text.Substring(num3, text.Length - num3).Trim();
			}
		}
		int num4 = (request.Headers.TryGetValue("Content-Length", out var value) ? int.Parse(value) : 0);
		if (num4 < 0 || num4 > 67108864)
		{
			throw new InvalidDataException("图片数据过大");
		}
		request.Body = new byte[num4];
		int num5;
		for (int i = 0; i < num4; i += num5)
		{
			num5 = stream.Read(request.Body, i, num4 - i);
			if (num5 == 0)
			{
				throw new EndOfStreamException();
			}
		}
		return request;
	}

	private static void Respond(NetworkStream stream, int code, string type, byte[] bytes)
	{
		string value = code switch
		{
			404 => "Not Found", 
			403 => "Forbidden", 
			200 => "OK", 
			_ => "Bad Request", 
		};
		byte[] bytes2 = Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {value}\r\nContent-Type: {type}\r\nContent-Length: {bytes.Length}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n");
		stream.Write(bytes2);
		stream.Write(bytes);
	}

	private static void RespondFile(NetworkStream stream, string type, string file, bool cache = false)
	{
		using FileStream fileStream = File.OpenRead(file);
		string value = (cache ? "private, max-age=3600" : "no-store");
		byte[] bytes = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: {type}\r\nContent-Length: {fileStream.Length}\r\nCache-Control: {value}\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n");
		stream.Write(bytes);
		fileStream.CopyTo(stream, 65536);
	}

	private static void Json(NetworkStream stream, object value)
	{
		Respond(stream, 200, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(value, NetworkJsonOptions));
	}

	private static string String(JsonElement root, string key, string fallback = null)
	{
		if (!root.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String)
		{
			return fallback;
		}
		return value.GetString();
	}

	private static string Query(string query, string key, string fallback)
	{
		string[] array = query.Split('&');
		foreach (string text in array)
		{
			if (text.StartsWith(key + "=", StringComparison.Ordinal))
			{
				string text2 = text;
				int num = key.Length + 1;
				return Uri.UnescapeDataString(text2.Substring(num, text2.Length - num));
			}
		}
		return fallback;
	}

	private static AppearanceTheme ThemeSnapshot()
	{
		lock (Gate)
		{
			return JsonSerializer.Deserialize<AppearanceTheme>(JsonSerializer.SerializeToUtf8Bytes(AppearanceStore.Current, NetworkJsonOptions), AppearanceStore.JsonOptions);
		}
	}

	public static string EditorDocument()
	{
		using Stream stream = typeof(AppearanceHost).Assembly.GetManifestResourceStream("FrozenRA.Editor.html.gz");
		if (stream != null)
		{
			using (GZipStream stream2 = new GZipStream(stream, CompressionMode.Decompress))
			{
				using StreamReader streamReader = new StreamReader(stream2, Encoding.UTF8);
				return streamReader.ReadToEnd();
			}
		}
		return File.ReadAllText(Path.Combine(Path.GetDirectoryName(typeof(AppearanceHost).Assembly.Location), "FrozenRAEditor.html"));
	}

	private static void Handle(TcpClient client)
	{
		using (client)
		{
			client.ReceiveTimeout = 20000;
			client.SendTimeout = 20000;
			NetworkStream stream = client.GetStream();
			using BufferedStream stream2 = new BufferedStream(stream, 8192);
			try
			{
				Request request = ReadRequest(stream2);
				Uri uri = new Uri("http://127.0.0.1:" + _port + request.Path);
				string text = Uri.UnescapeDataString(uri.AbsolutePath);
				string text2 = uri.Query.TrimStart('?');
				if ((!request.Headers.TryGetValue("X-InFalsus-Key", out var value) || !(value == Token)) && !text2.Split('&').Any((string part) => part == "key=" + Token))
				{
					Respond(stream, 403, "text/plain", Encoding.UTF8.GetBytes("请从游戏内按 " + AppearanceStore.Current.Hotkeys.Editor + " 打开编辑器 / Open the editor from the game"));
					return;
				}
				if (request.Headers.TryGetValue("Origin", out var value2) && value2 != "http://127.0.0.1:" + _port)
				{
					throw new InvalidDataException("请求来源不匹配");
				}
				bool flag;
				switch (text)
				{
				case "/api/play-history":
				case "/api/records-preview.png":
				case "/api/records-export":
				case "/api/export":
				case "/api/b30-preview.png":
				case "/api/overlay.png":
				case "/api/b30.png":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				if (flag)
				{
					PresentationState.WaitForIdle();
				}
				if (request.Method == "GET" && text == "/")
				{
					string s = EditorDocument().Replace("<!--IF_HOST-->", "<script>window.IF_HOST=" + JsonSerializer.Serialize(new
					{
						key = Token,
						port = _port
					}) + ";</script>");
					Respond(stream, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(s));
					return;
				}
				if (request.Method == "GET" && text == "/api/state")
				{
					RatingSnapshot ratingSnapshot = new RatingSnapshot();
					IEnumerable<ChartRating> source = ratingSnapshot.Charts.Take(39);
					Json(stream, new
					{
						gameplay = PresentationState.Gameplay,
						songTitle = SongTitles.Equipped(AppearanceStore.Current),
						packBackground = PackBackgrounds.Equipped(AppearanceStore.Current),
						theme = AppearanceStore.Current,
						exportDirectory = B30ExportFiles.ResolveDirectory(AppearanceStore.Current.ExportDirectory),
						defaultExportDirectory = B30ExportFiles.DefaultDirectory,
						rating = ratingSnapshot.Rating,
						ratingDisplay = RatingDeltaEffect.FormatRating(ratingSnapshot.Rating),
						delta = ratingSnapshot.Delta,
						name = ratingSnapshot.Name,
						charts = source.Select((ChartRating c, int i) => new
						{
							rank = i + 1,
							songId = c.SongId,
							title = SongInfoCache.GetName(c.SongId),
							artist = SongInfoCache.GetArtist(c.SongId),
							baseName = SongInfoCache.GetBaseName(c.SongId),
							rating = c.Rating,
							score = c.Score,
							difficulty = c.Difficulty,
							difficultyColor = ChartBadge.DifficultyColor(c.Difficulty),
							constant = c.Constant,
							dive = c.PaceValue,
							grade = ChartBadge.Grade(c.Score),
							clear = ChartBadge.Clear(c),
							isFC = c.IsFC,
							isPM = c.IsPM
						})
					});
					return;
				}
				if (request.Method == "GET" && text == "/api/collections")
				{
					AppearanceTheme appearanceTheme = ThemeSnapshot();
					Json(stream, new
					{
						items = SongTitles.Collection(appearanceTheme),
						equipped = SongTitles.Equipped(appearanceTheme),
						selectedSongId = appearanceTheme.SongTitleId,
						selectedTier = appearanceTheme.SongTitleTier,
						saveError = (CollectibleArchive.LastSaveError != null)
					});
					return;
				}
				if (request.Method == "GET" && text == "/api/pack-backgrounds")
				{
					AppearanceTheme appearanceTheme2 = ThemeSnapshot();
					Json(stream, new
					{
						items = PackBackgrounds.Collection(appearanceTheme2),
						equipped = PackBackgrounds.Equipped(appearanceTheme2),
						selectedPackId = appearanceTheme2.PackBackgroundId,
						selectedTier = appearanceTheme2.PackBackgroundTier,
						selectedVariant = appearanceTheme2.PackBackgroundVariant,
						saveError = (CollectibleArchive.LastSaveError != null)
					});
					return;
				}
				if (request.Method == "POST" && text == "/api/pack-background")
				{
					using (JsonDocument jsonDocument = JsonDocument.Parse((ReadOnlyMemory<byte>)request.Body, default(JsonDocumentOptions)))
					{
						string text3 = String(jsonDocument.RootElement, "packId", "").Trim();
						string text4 = String(jsonDocument.RootElement, "tier", "static");
						string text5 = String(jsonDocument.RootElement, "variant", "base");
						if (text3.Length > 0 && !PackBackgrounds.CanEquip(text3, text4, text5))
						{
							throw new InvalidDataException("该曲包背景尚未解锁");
						}
						lock (Gate)
						{
							AppearanceTheme appearanceTheme3 = ThemeSnapshot();
							appearanceTheme3.PackBackgroundId = text3;
							appearanceTheme3.PackBackgroundTier = text4;
							appearanceTheme3.PackBackgroundVariant = text5;
							AppearanceStore.Save(appearanceTheme3);
							Json(stream, new
							{
								ok = true,
								equipped = PackBackgrounds.Equipped(appearanceTheme3)
							});
							return;
						}
					}
				}
				if (request.Method == "POST" && text == "/api/song-title")
				{
					using (JsonDocument jsonDocument2 = JsonDocument.Parse((ReadOnlyMemory<byte>)request.Body, default(JsonDocumentOptions)))
					{
						string text6 = String(jsonDocument2.RootElement, "songId", "").Trim();
						string text7 = String(jsonDocument2.RootElement, "tier", "gold");
						if (text6.Length > 0 && !SongTitles.CanEquip(text6, text7))
						{
							throw new InvalidDataException("该称号尚未解锁");
						}
						lock (Gate)
						{
							AppearanceTheme appearanceTheme4 = ThemeSnapshot();
							appearanceTheme4.SongTitleId = text6;
							appearanceTheme4.SongTitleTier = text7;
							AppearanceStore.Save(appearanceTheme4);
							Json(stream, new
							{
								ok = true,
								equipped = SongTitles.Equipped(appearanceTheme4)
							});
							return;
						}
					}
				}
				if (request.Method == "GET" && text == "/api/play-history")
				{
					int.TryParse(Query(text2, "offset", "0"), out var result);
					Json(stream, PlayHistoryStore.View(Query(text2, "songId", ""), Query(text2, "difficulty", ""), result, ThemeSnapshot()));
					return;
				}
				if (request.Method == "GET" && text == "/api/records")
				{
					RatingSnapshot ratingSnapshot2 = new RatingSnapshot();
					AppearanceTheme appearanceTheme5 = ThemeSnapshot();
					CompletionView view = CompletionRecords.Create(Query(text2, "level", "10.8"), ratingSnapshot2.Charts, appearanceTheme5, appearanceTheme5.State.Name, ratingSnapshot2.Rating, Query(text2, "pack", ""), Query(text2, "difficulty", "all"));
					Json(stream, new
					{
						view = view,
						historyRevision = PlayHistoryStore.Revision,
						appearanceGeneration = AppearanceStore.Generation,
						exportDirectory = B30ExportFiles.ResolveDirectory(appearanceTheme5.ExportDirectory)
					});
					return;
				}
				if (request.Method == "POST" && (text == "/api/records-preview.png" || text == "/api/records-export"))
				{
					using (JsonDocument jsonDocument3 = JsonDocument.Parse((ReadOnlyMemory<byte>)request.Body, default(JsonDocumentOptions)))
					{
						string selected = CompletionRecords.NormalizeLevel(String(jsonDocument3.RootElement, "level", "10.8"));
						RatingSnapshot ratingSnapshot3 = new RatingSnapshot();
						AppearanceTheme appearanceTheme6 = ThemeSnapshot();
						CompletionView completionView = CompletionRecords.Create(selected, ratingSnapshot3.Charts, appearanceTheme6, appearanceTheme6.State.Name, ratingSnapshot3.Rating, String(jsonDocument3.RootElement, "pack", ""), String(jsonDocument3.RootElement, "difficulty", "all"));
						if (text == "/api/records-preview.png")
						{
							string file = Path.Combine(AppearanceStore.Root, "appearance", "preview-records.png");
							lock (PreviewFileGate)
							{
								if (!AppearanceRenderer.CompletionTable(file, completionView, appearanceTheme6, preview: true))
								{
									throw new IOException("完成表预览生成失败");
								}
								RespondFile(stream, "image/png", file);
								return;
							}
						}
						string text8 = B30ExportFiles.ResolveDirectory(appearanceTheme6.ExportDirectory);
						Directory.CreateDirectory(text8);
						string text9;
						lock (RecordsExportGate)
						{
							text9 = CompletionRecords.NewExportPath(completionView, text8);
							if (!AppearanceRenderer.CompletionTable(text9, completionView, appearanceTheme6, preview: false))
							{
								throw new IOException("完成表导出失败");
							}
						}
						Plugin.Logger.LogInfo((object)("[Records] 已导出 " + text9));
						Json(stream, new
						{
							ok = true,
							file = text9,
							level = completionView.Level,
							pack = completionView.PackId,
							difficulty = completionView.Difficulty,
							counts = completionView.Counts
						});
						return;
					}
				}
				if (request.Method == "POST" && text == "/api/export-directory/browse")
				{
					using (JsonDocument jsonDocument4 = JsonDocument.Parse((ReadOnlyMemory<byte>)request.Body, default(JsonDocumentOptions)))
					{
						string text10 = ExportFolderPicker.Browse(B30ExportFiles.ResolveDirectory(String(jsonDocument4.RootElement, "directory", AppearanceStore.Current.ExportDirectory)));
						Json(stream, new
						{
							cancelled = (text10 == null),
							directory = text10
						});
						return;
					}
				}
				if (request.Method == "POST" && text == "/api/export-directory")
				{
					using (JsonDocument jsonDocument5 = JsonDocument.Parse((ReadOnlyMemory<byte>)request.Body, default(JsonDocumentOptions)))
					{
						lock (Gate)
						{
							AppearanceTheme appearanceTheme7 = JsonSerializer.Deserialize<AppearanceTheme>(JsonSerializer.SerializeToUtf8Bytes(AppearanceStore.Current, NetworkJsonOptions), AppearanceStore.JsonOptions);
							appearanceTheme7.ExportDirectory = B30ExportFiles.NormalizeDirectory(String(jsonDocument5.RootElement, "directory", ""));
							AppearanceStore.Save(appearanceTheme7);
							Json(stream, new
							{
								ok = true,
								exportDirectory = B30ExportFiles.ResolveDirectory(appearanceTheme7.ExportDirectory),
								defaultExportDirectory = B30ExportFiles.DefaultDirectory
							});
							return;
						}
					}
				}
				if (request.Method == "POST" && text == "/api/preferences")
				{
					using (JsonDocument jsonDocument6 = JsonDocument.Parse((ReadOnlyMemory<byte>)request.Body, default(JsonDocumentOptions)))
					{
						JsonElement rootElement = jsonDocument6.RootElement;
						lock (Gate)
						{
							AppearanceTheme appearanceTheme8 = JsonSerializer.Deserialize<AppearanceTheme>(JsonSerializer.SerializeToUtf8Bytes(AppearanceStore.Current, NetworkJsonOptions), AppearanceStore.JsonOptions);
							string text11 = String(rootElement, "interfaceLanguage", appearanceTheme8.InterfaceLanguage);
							bool flag2;
							switch (text11)
							{
							case "zh":
							case "ja":
							case "en":
								flag2 = true;
								break;
							default:
								flag2 = false;
								break;
							}
							if (!flag2)
							{
								throw new InvalidDataException("请选择中文、日本語或 English");
							}
							appearanceTheme8.InterfaceLanguage = text11;
							if (rootElement.TryGetProperty("hotkeys", out var value3))
							{
								appearanceTheme8.Hotkeys = JsonSerializer.Deserialize<HotkeySettings>(value3.GetRawText(), AppearanceStore.JsonOptions) ?? throw new InvalidDataException("缺少快捷键设置");
							}
							HotkeyBinding.Validate(appearanceTheme8.Hotkeys);
							AppearanceStore.Save(appearanceTheme8);
							Json(stream, new
							{
								ok = true,
								interfaceLanguage = appearanceTheme8.InterfaceLanguage,
								hotkeys = appearanceTheme8.Hotkeys
							});
							return;
						}
					}
				}
				if (request.Method == "POST" && text == "/api/theme")
				{
					using (JsonDocument jsonDocument7 = JsonDocument.Parse((ReadOnlyMemory<byte>)request.Body, default(JsonDocumentOptions)))
					{
						JsonElement rootElement2 = jsonDocument7.RootElement;
						lock (Gate)
						{
							AppearanceTheme appearanceTheme9 = JsonSerializer.Deserialize<AppearanceTheme>(JsonSerializer.SerializeToUtf8Bytes(AppearanceStore.Current, NetworkJsonOptions), AppearanceStore.JsonOptions);
							appearanceTheme9.State = JsonSerializer.Deserialize<AppearanceState>(rootElement2.GetProperty("state").GetRawText(), AppearanceStore.JsonOptions);
							appearanceTheme9.Preset = String(rootElement2, "preset", "poster");
							string[] array;
							if (rootElement2.TryGetProperty("resources", out var value4))
							{
								array = new string[2] { "art", "bg" };
								foreach (string text12 in array)
								{
									if (value4.TryGetProperty(text12, out var value5) && value5.ValueKind == JsonValueKind.Object)
									{
										string text13 = String(value5, "id");
										if (!string.IsNullOrWhiteSpace(text13) && (!appearanceTheme9.Images.TryGetValue(text12, out var value6) || !(value6.Id == text13)))
										{
											string text14 = String(value5, "src");
											if (text14 == null || !text14.StartsWith("data:"))
											{
												throw new InvalidDataException("图片尚未导入，请重新选择文件");
											}
											string text15 = SaveData(text14, "image", text12);
											string text16 = String(value5, "originalSrc", text14);
											string originalFile = (text16.StartsWith("data:") ? SaveData(text16, "image", text12 + "-original") : (value6?.OriginalFile ?? text15));
											appearanceTheme9.Images[text12] = new AppearanceResource
											{
												Id = text13,
												File = text15,
												OriginalFile = originalFile,
												Name = String(value5, "name", "已导入图片"),
												Crop = (value5.TryGetProperty("crop", out var value7) ? new JsonElement?(value7.Clone()) : ((JsonElement?)null))
											};
										}
									}
								}
							}
							if (rootElement2.TryGetProperty("fonts", out var value8))
							{
								foreach (JsonProperty item in value8.EnumerateObject())
								{
									if (!appearanceTheme9.Fonts.ContainsKey(item.Name))
									{
										appearanceTheme9.Fonts[item.Name] = new AppearanceResource
										{
											Id = item.Name,
											File = SaveData(String(item.Value, "src"), "font", "font"),
											Name = String(item.Value, "name", "自定义字体")
										};
									}
								}
							}
							array = new string[2] { "art", "bg" };
							foreach (string text17 in array)
							{
								if (((text17 == "art") ? appearanceTheme9.State.Art : appearanceTheme9.State.Bg) == "custom" && (!appearanceTheme9.Images.TryGetValue(text17, out var value9) || !appearanceTheme9.State.ImageIds.TryGetValue(text17, out var value10) || value9.Id != value10))
								{
									throw new InvalidDataException("请重新导入" + ((text17 == "art") ? "人物图片" : "背景图片"));
								}
							}
							AppearanceStore.Save(appearanceTheme9);
							Plugin.PlayerName = appearanceTheme9.State.Name;
							File.WriteAllText(Path.Combine(AppearanceStore.Root, "name.txt"), Plugin.PlayerName);
						}
						Plugin.Logger.LogInfo((object)"[Appearance] 外观已保存并应用");
						Json(stream, new
						{
							ok = true,
							theme = AppearanceStore.Current
						});
						return;
					}
				}
				if (request.Method == "POST" && text == "/api/export")
				{
					Plugin.ExportB30Image();
					Json(stream, new
					{
						ok = true
					});
					return;
				}
				if (request.Method == "POST" && text == "/api/b30-preview.png")
				{
					using (JsonDocument jsonDocument8 = JsonDocument.Parse((ReadOnlyMemory<byte>)request.Body, default(JsonDocumentOptions)))
					{
						AppearanceTheme appearanceTheme10;
						lock (Gate)
						{
							appearanceTheme10 = JsonSerializer.Deserialize<AppearanceTheme>(JsonSerializer.SerializeToUtf8Bytes(AppearanceStore.Current, NetworkJsonOptions), AppearanceStore.JsonOptions);
						}
						appearanceTheme10.State = JsonSerializer.Deserialize<AppearanceState>(jsonDocument8.RootElement.GetProperty("state").GetRawText(), AppearanceStore.JsonOptions);
						appearanceTheme10.Preset = String(jsonDocument8.RootElement, "preset", appearanceTheme10.Preset);
						AppearanceStore.Validate(appearanceTheme10);
						RatingSnapshot ratingSnapshot4 = new RatingSnapshot();
						string file2 = Path.Combine(AppearanceStore.Root, "appearance", "preview-b30-fast.png");
						lock (PreviewFileGate)
						{
							if (!AppearanceRenderer.PreviewB30(file2, appearanceTheme10.State.Name, ratingSnapshot4.Rating, ratingSnapshot4.Charts, appearanceTheme10))
							{
								throw new IOException("B30 预览生成失败");
							}
							RespondFile(stream, "image/png", file2);
							return;
						}
					}
				}
				if (request.Method == "GET" && (text == "/api/overlay.png" || text == "/api/b30.png"))
				{
					string file3 = Path.Combine(AppearanceStore.Root, "appearance", text.EndsWith("overlay.png") ? "preview-overlay.png" : "preview-b30.png");
					lock (text.EndsWith("overlay.png") ? OverlayFileGate : B30FileGate)
					{
						RatingSnapshot ratingSnapshot5 = new RatingSnapshot();
						if (text.EndsWith("overlay.png"))
						{
							AppearanceRenderer.SaveOverlay(file3, AppearanceStore.Current.State.Name, RatingDeltaEffect.FormatRating(ratingSnapshot5.Rating), Enumerable.Contains(text2.Split('&'), "deltaPreview=1") ? "+0.020" : ratingSnapshot5.Delta);
						}
						else
						{
							AppearanceRenderer.ExportB30(file3, AppearanceStore.Current.State.Name, ratingSnapshot5.Rating, ratingSnapshot5.Charts, AppearanceStore.Current.State.B30Jackets);
						}
						RespondFile(stream, "image/png", file3);
						return;
					}
				}
				if (request.Method == "GET" && text.StartsWith("/assets/"))
				{
					string assetRelative = text.Substring(8);
					string runtimeKey = RuntimeGameImages.NormalizeAssetPath(assetRelative);
					if (runtimeKey.StartsWith("game:", StringComparison.OrdinalIgnoreCase))
					{
						byte[] runtimePng = RuntimeGameImages.GetPng(runtimeKey);
						if (runtimePng != null && runtimePng.Length > 0)
						{
							Respond(stream, 200, "image/png", runtimePng);
						}
						else
						{
							string fallbackRelative = assetRelative.StartsWith("jacket/", StringComparison.OrdinalIgnoreCase) || assetRelative.StartsWith("appearance/builtin/packs/", StringComparison.OrdinalIgnoreCase)
								? (assetRelative.StartsWith("jacket/", StringComparison.OrdinalIgnoreCase) ? "appearance/builtin/frozenra-art.png" : "appearance/builtin/pack-placeholder.png")
								: null;
							string fallbackPath = fallbackRelative != null ? AppearanceStore.SafePath(fallbackRelative) : null;
							if (fallbackPath != null && File.Exists(fallbackPath))
							{
								RespondFile(stream, "image/png", fallbackPath, cache: true);
							}
							else
							{
								Respond(stream, 404, "text/plain", Array.Empty<byte>());
							}
						}
						return;
					}
					string text18 = text;
					string text19 = AppearanceStore.SafePath(assetRelative);
					string text20 = Path.GetExtension(text19).ToLowerInvariant();
					string text21;
					switch (text20)
					{
					case ".png":
						text18 = "image/png";
						break;
					case ".jpg":
					case ".jpeg":
						flag = true;
						goto IL_13e0;
					default:
						{
							flag = false;
							goto IL_13e0;
						}
						IL_13e0:
						if (flag)
						{
							text21 = "image/jpeg";
						}
						else
						{
							string text22;
							bool flag2;
							switch (text20)
							{
							case ".webp":
								text22 = "image/webp";
								break;
							case ".ttf":
							case ".otf":
								flag2 = true;
								goto IL_1428;
							default:
								{
									flag2 = false;
									goto IL_1428;
								}
								IL_1428:
								text22 = (flag2 ? "font/ttf" : null);
								break;
							}
							text21 = text22;
						}
						text18 = text21;
						break;
					}
					string text23 = text18;
					if (text23 == null || !File.Exists(text19))
					{
						Respond(stream, 404, "text/plain", Array.Empty<byte>());
					}
					else
					{
						RespondFile(stream, text23, text19, cache: true);
					}
				}
				else
				{
					Respond(stream, 404, "text/plain", Array.Empty<byte>());
				}
			}
			catch (Exception ex)
			{
				Plugin.Logger.LogWarning((object)("[Appearance] 编辑器请求失败: " + ex.Message));
				try
				{
					Respond(stream, 400, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
					{
						error = ex.Message
					})));
				}
				catch
				{
				}
			}
		}
	}

	private static string SaveData(string data, string kind, string label)
	{
		if (string.IsNullOrEmpty(data) || !data.StartsWith("data:"))
		{
			throw new InvalidDataException("文件数据缺失");
		}
		int num = data.IndexOf(',');
		if (num < 0 || !data.Substring(0, num).Contains(";base64"))
		{
			throw new InvalidDataException("文件编码无效");
		}
		ReadOnlySpan<char> chars = data.AsSpan(num + 1);
		byte[] array;
		int bytesWritten;
		string text2;
		bool num2;
		checked
		{
			array = new byte[unchecked(checked(chars.Length + 3) / 4) * 3];
			if (!Convert.TryFromBase64Chars(chars, array, out bytesWritten))
			{
				throw new FormatException("Invalid Base64 data");
			}
			if (bytesWritten == 0 || bytesWritten > 41943040)
			{
				throw new InvalidDataException("文件大小无效");
			}
			if (kind == "font")
			{
				bool flag = bytesWritten < 4;
				if (!flag)
				{
					bool flag2 = array[0] == 0 && array[1] == 1 && array[2] == 0 && array[3] == 0;
					if (!flag2)
					{
						string text = Encoding.ASCII.GetString(array, 0, 4);
						bool flag3 = ((text == "OTTO" || text == "ttcf") ? true : false);
						flag2 = flag3;
					}
					flag = !flag2;
				}
				if (flag)
				{
					throw new InvalidDataException("请选择有效的 TTF / OTF 字体");
				}
				text2 = ((Encoding.ASCII.GetString(array, 0, 4) == "OTTO") ? ".otf" : ".ttf");
				goto IL_024d;
			}
			string text3 = data.Substring(0, num);
			if (text3.Contains("image/png"))
			{
				text2 = ".png";
			}
			else if (text3.Contains("image/jpeg"))
			{
				text2 = ".jpg";
			}
			else
			{
				text2 = (text3.Contains("image/webp") ? ".webp" : null);
			}
			if (text2 == null)
			{
				throw new InvalidDataException("请选择 PNG / JPG / WebP 图片");
			}
			if (!(text2 == ".png"))
			{
				if (!(text2 == ".jpg"))
				{
					if (bytesWritten > 12 && Encoding.ASCII.GetString(array, 0, 4) == "RIFF")
					{
						num2 = Encoding.ASCII.GetString(array, 8, 4) == "WEBP";
						goto IL_0240;
					}
				}
				else if (bytesWritten > 3 && array[0] == byte.MaxValue)
				{
					num2 = array[1] == 216;
					goto IL_0240;
				}
			}
			else if (bytesWritten > 8 && array[0] == 137 && array[1] == 80 && array[2] == 78)
			{
				num2 = array[3] == 71;
				goto IL_0240;
			}
			goto IL_0242;
		}
		IL_0242:
		throw new InvalidDataException("图片内容与格式不匹配");
		IL_0240:
		if (!num2)
		{
			goto IL_0242;
		}
		goto IL_024d;
		IL_024d:
		Span<byte> span = array.AsSpan(0, bytesWritten);
		string text4 = Convert.ToHexString(SHA256.HashData(span)).Substring(0, 20).ToLowerInvariant();
		string text5 = "appearance/assets/" + label + "-" + text4 + text2;
		string path = AppearanceStore.SafePath(text5);
		if (!File.Exists(path))
		{
			using FileStream fileStream = File.Create(path);
			fileStream.Write(span);
		}
		return text5;
	}
}
