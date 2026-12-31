using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FrozenRA;

public static class AppearanceRenderer
{
	private sealed class PreviewImageEntry
	{
		public IntPtr Image;

		public long Stamp;

		public long Used;

		public int Bytes;

		public int Limit;
	}

	private sealed class RenderContext
	{
		public readonly object Gate;

		public readonly Dictionary<string, IntPtr> Images;

		public readonly Dictionary<string, (IntPtr Family, IntPtr Collection)> Families;

		public readonly Dictionary<IntPtr, Dictionary<char, bool>> Glyphs;

		public readonly HashSet<string> PrivateFonts;

		public readonly Dictionary<string, PreviewImageEntry> Previews = new Dictionary<string, PreviewImageEntry>(StringComparer.OrdinalIgnoreCase);

		public readonly Dictionary<IntPtr, (uint Width, uint Height)> OriginalSizes = new Dictionary<IntPtr, (uint, uint)>();

		public int Generation = -1;

		public int PreviewBytes;

		public long UseCounter;

		public string Resources;

		public AppearanceTheme Theme;

		public bool Preview;

		public int SourceImageLimit;

		public RenderContext()
			: this(new object(), new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase), new Dictionary<string, (IntPtr, IntPtr)>(), new Dictionary<IntPtr, Dictionary<char, bool>>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase))
		{
		}

		public RenderContext(object gate, Dictionary<string, IntPtr> images, Dictionary<string, (IntPtr, IntPtr)> families, Dictionary<IntPtr, Dictionary<char, bool>> glyphs, HashSet<string> fonts)
		{
			Gate = gate;
			Images = images;
			Families = families;
			Glyphs = glyphs;
			PrivateFonts = fonts;
		}
	}

	private readonly struct RenderScope(RenderContext value) : IDisposable
	{
		private readonly RenderContext previous = _context;

		public void Dispose()
		{
			_context = previous;
		}
	}

	private sealed class PreviewFile
	{
		public string File { get; set; }

		public uint Width { get; set; }

		public uint Height { get; set; }
	}

	private sealed class CachedExport
	{
		public string Key;

		public byte[] Png;
	}

	private struct StartupInput
	{
		public uint Version;

		public IntPtr Callback;

		public int SuppressThread;

		public int SuppressCodecs;
	}

	private struct Rect(float x, float y, float w, float h)
	{
		public float X = x;

		public float Y = y;

		public float W = w;

		public float H = h;
	}

	private struct Point(float x, float y)
	{
		public float X = x;

		public float Y = y;
	}

	private struct Matrix
	{
		public float M00;

		public float M01;

		public float M02;

		public float M03;

		public float M04;

		public float M10;

		public float M11;

		public float M12;

		public float M13;

		public float M14;

		public float M20;

		public float M21;

		public float M22;

		public float M23;

		public float M24;

		public float M30;

		public float M31;

		public float M32;

		public float M33;

		public float M34;

		public float M40;

		public float M41;

		public float M42;

		public float M43;

		public float M44;
	}

	internal sealed record SongTitlePlacement(float X, float Y, float Width, float Height, double Opacity, string Tier);

	private static readonly object StartupGate = new object();

	private static readonly object FontRegistrationGate = new object();

	private static readonly Dictionary<string, int> FontRegistrations = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

	[ThreadStatic]
	private static RenderContext _context;

	private const int PreviewImageBudget = 8388608;

	private static readonly object PreviewDiskGate = new object();

	private const int PixelArgb = 2498570;

	private static readonly object Gate = new object();

	private static readonly Dictionary<string, IntPtr> Images = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<string, (IntPtr Family, IntPtr Collection)> Families = new Dictionary<string, (IntPtr, IntPtr)>();

	private static readonly Dictionary<IntPtr, Dictionary<char, bool>> Glyphs = new Dictionary<IntPtr, Dictionary<char, bool>>();

	private static readonly HashSet<string> PrivateGdiFonts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private static readonly RenderContext OverlayContext = new RenderContext(Gate, Images, Families, Glyphs, PrivateGdiFonts);

	private static readonly RenderContext ExportContext = new RenderContext();

	private static readonly RenderContext PreviewContext = new RenderContext
	{
		Preview = true
	};

	private static readonly Dictionary<bool, CachedExport> Exports = new Dictionary<bool, CachedExport>();

	private const int ExportCacheBudget = 8388608;

	private static readonly Guid Png = new Guid("557cf406-1a04-11d3-9a73-0000f81ef32e");

	private static IntPtr _token;

	private static readonly string[] GoldTitleColors = new string[5] { "#C98B32", "#FFF2B2", "#EABF60", "#FFF5C7", "#C98B32" };

	private static readonly string[] RainbowTitleColors = new string[6] { "#FF9CBF", "#FFD88D", "#B3F3B5", "#8EE7FF", "#BCA8FF", "#FFA8E3" };

	private static RenderContext Context => _context ?? OverlayContext;

	private static string ChartTitle(string id, AppearanceTheme theme)
	{
		return SongLocalization.Title(id, SongInfoCache.GetBaseName(id), SongInfoCache.GetName(id), theme.State.TitleLanguage);
	}

	private static string ChartArtist(string id, AppearanceTheme theme)
	{
		return SongLocalization.Artist(id, SongInfoCache.GetBaseName(id), SongInfoCache.GetArtist(id), theme.State.TitleLanguage);
	}

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipScaleWorldTransform(IntPtr graphics, float sx, float sy, int order);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDrawImageRectI(IntPtr graphics, IntPtr image, int x, int y, int width, int height);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipCloneBitmapAreaI(int x, int y, int width, int height, int format, IntPtr source, out IntPtr clone);

	private static string ResourceKey(AppearanceTheme theme)
	{
		StringBuilder stringBuilder = new StringBuilder(AppearanceStore.Root).Append('|').Append(theme.State.Art).Append('|')
			.Append(theme.State.Bg);
		foreach (KeyValuePair<string, AppearanceResource> image in theme.Images)
		{
			stringBuilder.Append('|').Append(image.Key).Append(':')
				.Append(image.Value.File);
		}
		foreach (KeyValuePair<string, AppearanceResource> font in theme.Fonts)
		{
			stringBuilder.Append('|').Append(font.Key).Append(':')
				.Append(font.Value.File);
		}
		return stringBuilder.ToString();
	}

	private static void ClearContext(RenderContext context, bool clearPreviews = true)
	{
		foreach (IntPtr value in context.Images.Values)
		{
			DisposeBitmap(value);
		}
		context.Images.Clear();
		foreach (var value2 in context.Families.Values)
		{
			if (value2.Family != IntPtr.Zero)
			{
				GdipDeleteFontFamily(value2.Family);
			}
			IntPtr collection = value2.Collection;
			if (collection != IntPtr.Zero)
			{
				GdipDeletePrivateFontCollection(ref collection);
			}
		}
		context.Families.Clear();
		context.Glyphs.Clear();
		foreach (string privateFont in context.PrivateFonts)
		{
			ReleasePrivateFont(privateFont);
		}
		context.PrivateFonts.Clear();
		if (clearPreviews)
		{
			ClearPreviewImages(context);
		}
	}

	private static void ClearPreviewImages(RenderContext context)
	{
		foreach (PreviewImageEntry value in context.Previews.Values)
		{
			DisposeBitmap(value.Image);
		}
		context.Previews.Clear();
		context.OriginalSizes.Clear();
		context.PreviewBytes = 0;
	}

	private static void RemovePreview(RenderContext context, string file)
	{
		PreviewImageEntry previewImageEntry = context.Previews[file];
		context.Previews.Remove(file);
		context.OriginalSizes.Remove(previewImageEntry.Image);
		context.PreviewBytes -= previewImageEntry.Bytes;
		DisposeBitmap(previewImageEntry.Image);
	}

	private static void RegisterPrivateFont(string file)
	{
		lock (FontRegistrationGate)
		{
			if (FontRegistrations.TryGetValue(file, out var value))
			{
				FontRegistrations[file] = value + 1;
			}
			else if (AddFontResourceExW(file, 16u, IntPtr.Zero) > 0)
			{
				FontRegistrations[file] = 1;
			}
		}
	}

	private static void ReleasePrivateFont(string file)
	{
		lock (FontRegistrationGate)
		{
			if (FontRegistrations.TryGetValue(file, out var value))
			{
				if (value > 1)
				{
					FontRegistrations[file] = value - 1;
					return;
				}
				FontRegistrations.Remove(file);
				RemoveFontResourceExW(file, 16u, IntPtr.Zero);
			}
		}
	}

	private static IntPtr PreviewImage(string file, int limit = 0)
	{
		bool flag = limit > 0;
		if (limit == 0)
		{
			limit = PreviewLimit(file);
		}
		RenderContext context = Context;
		long ticks = File.GetLastWriteTimeUtc(file).Ticks;
		if (context.Previews.TryGetValue(file, out var value))
		{
			if (value.Stamp == ticks && value.Limit == limit)
			{
				value.Used = ++context.UseCounter;
				return value.Image;
			}
			RemovePreview(context, file);
		}
		string directory = Path.Combine(AppearanceStore.Root, "appearance", "cache", flag ? "completion-thumbnails" : "thumbnails");
		PreviewFile previewFile = PreparePreviewImage(file, directory, limit);
		if (previewFile == null)
		{
			return IntPtr.Zero;
		}
		IntPtr intPtr = LoadPreviewBitmap(previewFile.File);
		if (intPtr == IntPtr.Zero)
		{
			return IntPtr.Zero;
		}
		try
		{
			GdipGetImageWidth(intPtr, out var w);
			GdipGetImageHeight(intPtr, out var h);
			int num = checked((int)(w * h * 4));
			while (context.PreviewBytes + num > 8388608 && context.Previews.Count > 0)
			{
				string file2 = null;
				long num2 = long.MaxValue;
				foreach (KeyValuePair<string, PreviewImageEntry> preview in context.Previews)
				{
					if (preview.Value.Used < num2)
					{
						num2 = preview.Value.Used;
						file2 = preview.Key;
					}
				}
				RemovePreview(context, file2);
			}
			context.Previews[file] = new PreviewImageEntry
			{
				Image = intPtr,
				Stamp = ticks,
				Used = ++context.UseCounter,
				Bytes = num,
				Limit = limit
			};
			context.OriginalSizes[intPtr] = (previewFile.Width, previewFile.Height);
			context.PreviewBytes += num;
			IntPtr result = intPtr;
			intPtr = IntPtr.Zero;
			return result;
		}
		finally
		{
			DisposeBitmap(intPtr);
		}
	}

	private static IntPtr LoadPreviewBitmap(string file)
	{
		if (GdipCreateBitmapFromFile(file, out var bitmap) != 0)
		{
			return IntPtr.Zero;
		}
		try
		{
			GdipGetImageWidth(bitmap, out var w);
			GdipGetImageHeight(bitmap, out var h);
			Check(GdipCloneBitmapAreaI(0, 0, (int)w, (int)h, 2498570, bitmap, out var clone), "preview detach");
			return clone;
		}
		finally
		{
			DisposeBitmap(bitmap);
		}
	}

	private static int PreviewLimit(string file)
	{
		if (file.IndexOf(Path.DirectorySeparatorChar + "jacket" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) < 0)
		{
			return 768;
		}
		return 160;
	}

	private static PreviewFile PreparePreviewImage(string file, string directory, int limit)
	{
		FileInfo fileInfo = new FileInfo(file);
		if (!fileInfo.Exists)
		{
			return null;
		}
		string text = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file + "|" + fileInfo.LastWriteTimeUtc.Ticks + "|" + fileInfo.Length + "|" + limit + "|1"))).ToLowerInvariant();
		string text2 = Path.Combine(directory, "b30-" + text + ".png");
		string path = text2 + ".json";
		lock (PreviewDiskGate)
		{
			if (File.Exists(text2) && File.Exists(path))
			{
				try
				{
					PreviewFile previewFile = JsonSerializer.Deserialize<PreviewFile>(File.ReadAllText(path));
					if (previewFile.Width != 0 && previewFile.Height != 0)
					{
						previewFile.File = text2;
						return previewFile;
					}
				}
				catch (JsonException)
				{
				}
			}
			Directory.CreateDirectory(directory);
			lock (StartupGate)
			{
				if (_token == IntPtr.Zero)
				{
					StartupInput input = new StartupInput
					{
						Version = 1u
					};
					Check(GdiplusStartup(out _token, ref input, IntPtr.Zero), "GDI+ startup");
				}
			}
			if (GdipCreateBitmapFromFile(file, out var bitmap) != 0)
			{
				return null;
			}
			IntPtr image = IntPtr.Zero;
			try
			{
				GdipGetImageWidth(bitmap, out var w);
				GdipGetImageHeight(bitmap, out var h);
				double num = Math.Min(1.0, (double)limit / (double)Math.Max(w, h));
				int num2 = Math.Max(1, (int)Math.Round((double)w * num));
				int num3 = Math.Max(1, (int)Math.Round((double)h * num));
				image = Bitmap(num2, num3, out var g);
				try
				{
					Check(GdipDrawImageRectI(g, bitmap, 0, 0, num2, num3), "preview image");
				}
				finally
				{
					GdipDeleteGraphics(g);
				}
				string text3 = text2 + ".tmp";
				Guid encoder = Png;
				Check(GdipSaveImageToFile(image, text3, ref encoder, IntPtr.Zero), "preview cache");
				File.Move(text3, text2, overwrite: true);
				PreviewFile previewFile2 = new PreviewFile
				{
					File = text2,
					Width = w,
					Height = h
				};
				File.WriteAllText(path, JsonSerializer.Serialize(previewFile2));
				TrimPreviewFiles(directory);
				return previewFile2;
			}
			finally
			{
				DisposeBitmap(image);
				DisposeBitmap(bitmap);
			}
		}
	}

	private static void TrimPreviewFiles(string directory)
	{
		List<FileInfo> list = new List<FileInfo>();
		long num = 0L;
		string[] files = Directory.GetFiles(directory, "b30-*.png");
		for (int i = 0; i < files.Length; i++)
		{
			FileInfo fileInfo = new FileInfo(files[i]);
			list.Add(fileInfo);
			num += fileInfo.Length;
		}
		list.Sort((FileInfo a, FileInfo b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
		foreach (FileInfo item in list)
		{
			if (num <= 16777216)
			{
				break;
			}
			if (item.Name.Length != 72)
			{
				continue;
			}
			try
			{
				long length = item.Length;
				item.Delete();
				num -= length;
				string path = item.FullName + ".json";
				if (File.Exists(path))
				{
					File.Delete(path);
				}
			}
			catch (IOException)
			{
			}
		}
	}

	public static int PreparePreviewCache(string root)
	{
		root = Path.GetFullPath(root);
		string directory = Path.Combine(root, "appearance", "cache", "thumbnails");
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		string[] array = new string[2] { "jacket", "appearance/builtin" };
		foreach (string path in array)
		{
			string path2 = Path.Combine(root, path);
			if (Directory.Exists(path2))
			{
				string[] files = Directory.GetFiles(path2, "*.png");
				foreach (string item in files)
				{
					hashSet.Add(item);
				}
			}
		}
		string path3 = Path.Combine(root, "appearance", "theme.json");
		if (File.Exists(path3))
		{
			foreach (AppearanceResource value in JsonSerializer.Deserialize<AppearanceTheme>(File.ReadAllText(path3), AppearanceStore.JsonOptions).Images.Values)
			{
				string fullPath = Path.GetFullPath(Path.Combine(root, value.File));
				if (fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(fullPath))
				{
					hashSet.Add(fullPath);
				}
			}
		}
		int num = 0;
		foreach (string item2 in hashSet)
		{
			if (PreparePreviewImage(item2, directory, PreviewLimit(item2)) != null)
			{
				num++;
			}
		}
		return num;
	}

	public static bool PreviewB30(string file, string name, double rating, List<ChartRating> charts, AppearanceTheme theme, int maximumWidth = 1000)
	{
		return SaveB30(file, name, rating, charts, theme.State.B30Jackets, DateTimeOffset.Now, theme, Math.Clamp(maximumWidth, 400, 1200));
	}

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdiplusStartup(out IntPtr token, ref StartupInput input, IntPtr output);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	internal static extern int GdipCreateBitmapFromScan0(int w, int h, int stride, int format, IntPtr data, out IntPtr bitmap);

	[DllImport("gdiplus.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int GdipCreateBitmapFromFile(string file, out IntPtr bitmap);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDisposeImage(IntPtr image);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipGetImageGraphicsContext(IntPtr image, out IntPtr graphics);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDeleteGraphics(IntPtr graphics);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipGetImageWidth(IntPtr image, out uint w);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipGetImageHeight(IntPtr image, out uint h);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipGraphicsClear(IntPtr g, int color);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipSetSmoothingMode(IntPtr g, int mode);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipSetInterpolationMode(IntPtr g, int mode);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipSetTextRenderingHint(IntPtr g, int mode);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipCreateSolidFill(int color, out IntPtr brush);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipFillRectangle(IntPtr g, IntPtr brush, float x, float y, float w, float h);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDeleteBrush(IntPtr brush);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipCreatePen1(int color, float width, int unit, out IntPtr pen);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDrawRectangle(IntPtr g, IntPtr pen, float x, float y, float w, float h);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDeletePen(IntPtr pen);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipCreateLineBrushFromRect(ref Rect rect, int c1, int c2, int mode, int wrap, out IntPtr brush);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipCreatePath(int fill, out IntPtr path);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipAddPathPolygon(IntPtr path, [In] Point[] points, int count);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipFillPath(IntPtr g, IntPtr brush, IntPtr path);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDrawPath(IntPtr g, IntPtr pen, IntPtr path);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDrawLines(IntPtr g, IntPtr pen, [In] Point[] points, int count);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipAddPathArc(IntPtr path, float x, float y, float w, float h, float start, float sweep);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipClosePathFigure(IntPtr path);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipSetClipPath(IntPtr g, IntPtr path, int mode);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDeletePath(IntPtr path);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipSaveGraphics(IntPtr graphics, out uint state);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipRestoreGraphics(IntPtr graphics, uint state);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipSetClipRect(IntPtr graphics, float x, float y, float w, float h, int mode);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipCreateImageAttributes(out IntPtr attributes);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDisposeImageAttributes(IntPtr attributes);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipSetImageAttributesColorMatrix(IntPtr attributes, int type, int enable, ref Matrix matrix, IntPtr gray, int flags);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDrawImagePointsRect(IntPtr g, IntPtr image, [In] Point[] points, int count, float sx, float sy, float sw, float sh, int unit, IntPtr attr, IntPtr callback, IntPtr callbackData);

	[DllImport("gdiplus.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int GdipCreateFontFamilyFromName(string name, IntPtr collection, out IntPtr family);

	[DllImport("gdiplus.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int GdipGetFamilyName(IntPtr family, StringBuilder name, int language);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipCloneFontFamily(IntPtr family, out IntPtr clone);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDeleteFontFamily(IntPtr family);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipNewPrivateFontCollection(out IntPtr collection);

	[DllImport("gdiplus.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int GdipPrivateAddFontFile(IntPtr collection, string file);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipGetFontCollectionFamilyList(IntPtr collection, int count, [Out] IntPtr[] families, out int found);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDeletePrivateFontCollection(ref IntPtr collection);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipCreateFont(IntPtr family, float size, int style, int unit, out IntPtr font);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDeleteFont(IntPtr font);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipGetFontSize(IntPtr font, out float size);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipGetFontStyle(IntPtr font, out int style);

	[DllImport("gdiplus.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int GdipAddPathString(IntPtr path, string text, int length, IntPtr family, int style, float size, ref Rect layout, IntPtr format);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipGetPathWorldBounds(IntPtr path, out Rect bounds, IntPtr matrix, IntPtr pen);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipCreateMatrix2(float m11, float m12, float m21, float m22, float dx, float dy, out IntPtr matrix);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipTransformPath(IntPtr path, IntPtr matrix);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDeleteMatrix(IntPtr matrix);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipCreateStringFormat(int flags, int language, out IntPtr format);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipSetStringFormatTrimming(IntPtr format, int trimming);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipSetStringFormatAlign(IntPtr format, int alignment);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipSetStringFormatLineAlign(IntPtr format, int alignment);

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipDeleteStringFormat(IntPtr format);

	[DllImport("gdiplus.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int GdipDrawString(IntPtr g, string text, int length, IntPtr font, ref Rect rect, IntPtr format, IntPtr brush);

	[DllImport("gdiplus.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int GdipMeasureString(IntPtr g, string text, int length, IntPtr font, ref Rect rect, IntPtr format, out Rect bounds, out int fitted, out int lines);

	[DllImport("gdiplus.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int GdipSaveImageToFile(IntPtr image, string file, ref Guid encoder, IntPtr parameters);

	[DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int AddFontResourceExW(string file, uint flags, IntPtr reserved);

	[DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern bool RemoveFontResourceExW(string file, uint flags, IntPtr reserved);

	[DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern IntPtr CreateFontW(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeout, uint charset, uint outPrecision, uint clipPrecision, uint quality, uint pitch, string face);

	[DllImport("gdi32.dll", ExactSpelling = true)]
	private static extern IntPtr CreateCompatibleDC(IntPtr dc);

	[DllImport("gdi32.dll", ExactSpelling = true)]
	private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);

	[DllImport("gdi32.dll", ExactSpelling = true)]
	private static extern bool DeleteObject(IntPtr obj);

	[DllImport("gdi32.dll", ExactSpelling = true)]
	private static extern bool DeleteDC(IntPtr dc);

	[DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern uint GetGlyphIndicesW(IntPtr dc, string text, int count, [Out] ushort[] glyphs, uint flags);

	private static void Ready(AppearanceTheme theme)
	{
		lock (StartupGate)
		{
			if (_token == IntPtr.Zero)
			{
				StartupInput input = new StartupInput
				{
					Version = 1u
				};
				Check(GdiplusStartup(out _token, ref input, IntPtr.Zero), "GDI+ startup");
			}
		}
		RenderContext context = Context;
		if (context.Generation == AppearanceStore.Generation && context.Theme == theme)
		{
			return;
		}
		string text = ResourceKey(theme);
		if (context.Resources != text)
		{
			ClearContext(context, !context.Preview);
			if (context == ExportContext)
			{
				Exports.Clear();
			}
			context.Resources = text;
		}
		context.Generation = AppearanceStore.Generation;
		context.Theme = theme;
	}

	private static void Check(int status, string operation)
	{
		if (status != 0)
		{
			throw new InvalidOperationException(operation + " failed: " + status);
		}
	}

	public static void DisposeBitmap(IntPtr image)
	{
		if (image != IntPtr.Zero)
		{
			GdipDisposeImage(image);
		}
	}

	private static int Color(string hex, double alpha = 1.0, int fallback = -922119)
	{
		if (string.IsNullOrEmpty(hex))
		{
			return fallback;
		}
		if (int.TryParse(hex.TrimStart('#'), NumberStyles.HexNumber, null, out var result))
		{
			return (Math.Clamp((int)(255.0 * alpha), 0, 255) << 24) | (result & 0xFFFFFF);
		}
		return fallback;
	}

	private static void Fill(IntPtr g, Rect r, int color)
	{
		GdipCreateSolidFill(color, out var brush);
		try
		{
			GdipFillRectangle(g, brush, r.X, r.Y, r.W, r.H);
		}
		finally
		{
			GdipDeleteBrush(brush);
		}
	}

	private static void Stroke(IntPtr g, Rect r, int color, float width)
	{
		GdipCreatePen1(color, width, 2, out var pen);
		try
		{
			GdipDrawRectangle(g, pen, r.X, r.Y, r.W, r.H);
		}
		finally
		{
			GdipDeletePen(pen);
		}
	}

	private static void Polygon(IntPtr g, Point[] points, int color, float stroke = 0f)
	{
		GdipCreatePath(0, out var path);
		try
		{
			GdipAddPathPolygon(path, points, points.Length);
			if (stroke > 0f)
			{
				GdipCreatePen1(color, stroke, 2, out var pen);
				try
				{
					GdipDrawPath(g, pen, path);
					return;
				}
				finally
				{
					GdipDeletePen(pen);
				}
			}
			GdipCreateSolidFill(color, out var brush);
			try
			{
				GdipFillPath(g, brush, path);
			}
			finally
			{
				GdipDeleteBrush(brush);
			}
		}
		finally
		{
			GdipDeletePath(path);
		}
	}

	private static void Lines(IntPtr g, int color, float width, params Point[] points)
	{
		GdipCreatePen1(color, width, 2, out var pen);
		try
		{
			GdipDrawLines(g, pen, points, points.Length);
		}
		finally
		{
			GdipDeletePen(pen);
		}
	}

	private static Point[] HudShape(int w, int h, float inset = 0f)
	{
		float num = Math.Min(12f, Math.Min((float)w / 20f, (float)h / 7f));
		return new Point[7]
		{
			new Point(num, inset),
			new Point((float)w - num * 0.65f - inset, inset),
			new Point((float)w - inset, num * 0.65f),
			new Point((float)w - inset, (float)h - num),
			new Point((float)w - num, (float)h - inset),
			new Point(inset, (float)h - inset),
			new Point(inset, num)
		};
	}

	private static void HudClip(IntPtr g, int w, int h)
	{
		GdipCreatePath(0, out var path);
		Point[] array = HudShape(w, h);
		try
		{
			GdipAddPathPolygon(path, array, array.Length);
			GdipSetClipPath(g, path, 0);
		}
		finally
		{
			GdipDeletePath(path);
		}
	}

	private static void HudBackground(IntPtr g, AppearanceTheme theme, int w, int h)
	{
		Dictionary<string, AppearanceLayer> overlay = theme.State.Overlay;
		AppearanceLayer appearanceLayer = overlay["bg"];
		if (!appearanceLayer.Visible)
		{
			return;
		}
		if (AppearanceStore.ImageFile("bg", theme) != null)
		{
			Background(g, theme, overlay, w, h);
			return;
		}
		double num = appearanceLayer.Opacity / 100.0;
		Rect rect = new Rect(0f, 0f, w, h);
		GdipCreateLineBrushFromRect(ref rect, Color("#192932", num), Color("#101923", num), 0, 0, out var brush);
		try
		{
			GdipFillRectangle(g, brush, 0f, 0f, w, h);
		}
		finally
		{
			GdipDeleteBrush(brush);
		}
		float num2 = Math.Min((float)w / 420f, (float)h / 88f);
		float num3 = 12f * num2;
		Polygon(g, new Point[5]
		{
			new Point(46f * num2, 0f),
			new Point(115f * num2, 0f),
			new Point(40f * num2, h),
			new Point(0f, h),
			new Point(0f, 53f * num2)
		}, Color("#A8D6E4", num * 0.035));
		Polygon(g, new Point[4]
		{
			new Point(190f * num2, 0f),
			new Point(228f * num2, 0f),
			new Point(153f * num2, h),
			new Point(115f * num2, h)
		}, Color("#000711", num * 0.15));
		Polygon(g, new Point[4]
		{
			new Point(0f, num3 + 2f * num2),
			new Point(7f * num2, 5f * num2),
			new Point(7f * num2, 35f * num2),
			new Point(0f, 42f * num2)
		}, Color("#95EDF7", num * 0.55));
		AppearanceLayer appearanceLayer2 = overlay["art"];
		if (appearanceLayer2.Visible)
		{
			float num4 = (float)((double)w * appearanceLayer2.X / 100.0);
			Polygon(g, new Point[4]
			{
				new Point(num4 - 11f * num2, 0f),
				new Point(w, 0f),
				new Point(w, h),
				new Point(num4 - 43f * num2, h)
			}, Color(theme.State.Accent, num * 0.11));
			GdipSaveGraphics(g, out var state);
			GdipSetClipRect(g, Math.Max(0f, num4 - 27f * num2), 0f, w, h, 1);
			try
			{
				float num5 = Math.Max(6f, 10f * num2);
				for (float num6 = num4 - 27f * num2; num6 < (float)w; num6 += num5)
				{
					Lines(g, Color("#8CD8EB", num * 0.045), 0.65f, new Point(num6, 0f), new Point(num6, h));
				}
				for (float num7 = num5; num7 < (float)h; num7 += num5)
				{
					Lines(g, Color("#8CD8EB", num * 0.045), 0.65f, new Point(num4 - 27f * num2, num7), new Point(w, num7));
				}
			}
			finally
			{
				GdipRestoreGraphics(g, state);
			}
		}
		AppearanceLayer appearanceLayer3 = overlay["name"];
		AppearanceLayer appearanceLayer4 = overlay["rating"];
		if (appearanceLayer3.Visible && appearanceLayer4.Visible && appearanceLayer4.X - appearanceLayer3.X > 25.0)
		{
			float num8 = (float)((double)w * appearanceLayer4.X / 100.0) - 10f * num2;
			Lines(g, Color("#B3DCE6", num * 0.18), 0.7f, new Point(num8, 14f * num2), new Point(num8, (float)h - 16f * num2));
			Fill(g, new Rect(num8 - 1f, 14f * num2, 2f, 3f * num2), Color("#A2DFEB", num * 0.6));
		}
	}

	private static void HudFrame(IntPtr g, AppearanceTheme theme, int w, int h)
	{
		float num = Math.Min((float)w / 420f, (float)h / 88f);
		float num2 = Math.Max(1f, 0.9f * num);
		Polygon(g, HudShape(w, h, 1f), Color("#95CCDA", 0.3), num2);
		Lines(g, Color("#9AEAF5", 0.78), num2, new Point(2f, 32f * num), new Point(2f, 13f * num), new Point(13f * num, 2f), new Point(43f * num, 2f));
		Lines(g, Color("#8ACDD9", 0.5), num2, new Point(21f * num, h - 2), new Point(2f, h - 2), new Point(2f, (float)h - 20f * num));
		Lines(g, Color("#B5F2F7", 0.85), num2, new Point((float)w - 24f * num, 2f), new Point((float)w - 9f * num, 2f), new Point(w - 2, 9f * num), new Point(w - 2, 26f * num));
		Lines(g, Color("#96DBE7", 0.75), num2, new Point(w - 2, (float)h - 26f * num), new Point(w - 2, (float)h - 13f * num), new Point((float)w - 13f * num, h - 2), new Point((float)w - 33f * num, h - 2));
		Lines(g, Color("#75D8EB", 0.6), Math.Max(1f, num), new Point(51f * num, 1f), new Point((float)w * 0.7f, 1f));
		Lines(g, Color(theme.State.Accent, 0.85), Math.Max(1f, num), new Point((float)w * 0.7f, 1f), new Point((float)w - 25f * num, 1f));
		for (int i = 0; i < 3; i++)
		{
			Fill(g, new Rect(17f * num + (float)(i * 7) * num, (float)h - 7f * num, 4f * num, 1.3f * num), Color("#9CD8E4", 0.45 - (double)i * 0.1));
		}
		AppearanceLayer appearanceLayer = theme.State.Overlay["art"];
		if (appearanceLayer.Visible && appearanceLayer.X > 50.0)
		{
			float num3 = (float)((double)w * appearanceLayer.X / 100.0);
			Lines(g, Color("#C0EFF8", 0.3), num2, new Point(num3 - 11f * num, 2f), new Point(num3 - 17f * num, 16f * num));
			Lines(g, Color(theme.State.Accent, 0.7), num2, new Point(num3 - 33f * num, (float)h - 14f * num), new Point(num3 - 39f * num, h - 2), new Point(num3 - 22f * num, h - 2));
		}
	}

	private static void JacketBadges(IntPtr g, Rect jacket, ChartRating chart, AppearanceCanvas canvas, AppearanceTheme theme, bool includeGrade = true)
	{
		string text = (canvas.JacketClearStates ? ChartBadge.Clear(chart) : "");
		string hex = ChartBadge.ClearColor(chart);
		float num = Math.Clamp(jacket.W / 180f, 0.55f, 2.8f);
		float num2 = 3f * num;
		string hex2 = ChartBadge.DifficultyColor(chart.Difficulty);
		Rect r = new Rect(jacket.X + 1f, jacket.Y + 1f, jacket.W - 2f, jacket.H - 2f);
		if (canvas.JacketGlow > 0.0)
		{
			double num3 = canvas.JacketGlow / 100.0;
			(float, double)[] array = new (float, double)[4]
			{
				(14f, 0.05),
				(10f, 0.08),
				(6f, 0.14),
				(3f, 0.5)
			};
			for (int i = 0; i < array.Length; i++)
			{
				(float, double) tuple = array[i];
				Stroke(g, r, Color(hex2, tuple.Item2 * num3), tuple.Item1 * num);
			}
		}
		Stroke(g, r, Color(hex2, 0.95), 1.5f * num);
		if ((!canvas.JacketGrades || !includeGrade) && text.Length == 0)
		{
			return;
		}
		bool flag = !includeGrade;
		float num4 = (float)(flag ? 40 : 27) * num;
		float num5 = ((canvas.JacketGrades & includeGrade) ? ((float)((ChartBadge.Grade(chart.Score).Length == 3) ? 58 : 47) * num) : 0f);
		float num6 = ((text.Length > 0) ? ((float)(flag ? 64 : 38) * num) : 0f);
		float num7 = ((num5 > 0f && num6 > 0f) ? (3f * num) : 0f);
		float num8 = jacket.X + jacket.W - num2 - num5 - num6 - num7;
		float num9 = jacket.Y + jacket.H - num2 - num4;
		if (num6 > 0f)
		{
			Rect rect = new Rect(num8, num9, num6, num4);
			if (flag)
			{
				ArcClearMark(g, rect, text, num * 1.15f, theme);
			}
			else
			{
				Fill(g, rect, Color("#191223", 0.94));
				Stroke(g, rect, Color(hex, 0.85), num);
				Text(g, text, rect, 16f * num, "geometric", Color(hex), theme, bold: true, wrap: false, fit: false, glow: false, center: true, outline: false, bottom: false, middle: true, inkCenter: true);
			}
			num8 += num6 + num7;
		}
		if (num5 > 0f)
		{
			Fill(g, new Rect(num8, num9, num5, num4), Color("#101421", 0.94));
			Fill(g, new Rect(num8, num9 + num4 - 2f * num, num5, 2f * num), Color(ChartBadge.GradeColor(chart.Score), 0.8));
			Text(g, ChartBadge.Grade(chart.Score), new Rect(num8 + 6f * num, num9 + 2f * num, num5 - 7f * num, num4 - 2f * num), 18f * num, "geometric", Color(ChartBadge.GradeColor(chart.Score)), theme, bold: true);
		}
	}

	private static IntPtr Image(string file, bool retain, out bool owned)
	{
		owned = false;
		if (string.IsNullOrEmpty(file) || !File.Exists(file))
		{
			return IntPtr.Zero;
		}
		if (Context.Preview || Context.SourceImageLimit > 0)
		{
			return PreviewImage(file, Context.SourceImageLimit);
		}
		Dictionary<string, IntPtr> images = Context.Images;
		if (images.TryGetValue(file, out var value))
		{
			return value;
		}
		if (GdipCreateBitmapFromFile(file, out value) != 0)
		{
			value = IntPtr.Zero;
		}
		if (retain)
		{
			images[file] = value;
		}
		else
		{
			owned = value != IntPtr.Zero;
		}
		return value;
	}

	private static IntPtr FontFamily(string key, AppearanceTheme theme)
	{
		if (key == null)
		{
			key = "geometric";
		}
		Dictionary<string, (IntPtr, IntPtr)> families = Context.Families;
		if (families.TryGetValue(key, out var value))
		{
			return value.Item1;
		}
		IntPtr clone = IntPtr.Zero;
		IntPtr collection = IntPtr.Zero;
		string text = (theme.Fonts.TryGetValue(key, out var value2) ? AppearanceStore.SafePath(value2.File) : null);
		if (key == "completion-medal")
		{
			text = AppearanceStore.SafePath("appearance/builtin/fonts/FrozenRACompletionSeal.ttf");
		}
		if (text != null && File.Exists(text) && GdipNewPrivateFontCollection(out collection) == 0 && GdipPrivateAddFontFile(collection, text) == 0)
		{
			IntPtr[] array = new IntPtr[1];
			if (GdipGetFontCollectionFamilyList(collection, 1, array, out var found) == 0 && found > 0)
			{
				GdipCloneFontFamily(array[0], out clone);
			}
			if (Context.PrivateFonts.Add(text))
			{
				RegisterPrivateFont(text);
			}
		}
		if (clone == IntPtr.Zero)
		{
			if (collection != IntPtr.Zero)
			{
				GdipDeletePrivateFontCollection(ref collection);
				collection = IntPtr.Zero;
			}
			GdipCreateFontFamilyFromName(key switch
			{
				"mono" => "Consolas", 
				"serif" => "Georgia", 
				"symbols" => "Segoe UI Symbol", 
				"japanese" => "Yu Gothic UI", 
				"chinese" => "Microsoft YaHei UI", 
				"completion-medal" => "Yu Mincho", 
				_ => "Bahnschrift", 
			}, IntPtr.Zero, out clone);
			if (clone == IntPtr.Zero && key == "japanese")
			{
				GdipCreateFontFamilyFromName("Meiryo", IntPtr.Zero, out clone);
			}
			if (clone == IntPtr.Zero && key == "japanese")
			{
				GdipCreateFontFamilyFromName("Microsoft YaHei", IntPtr.Zero, out clone);
			}
			if (clone == IntPtr.Zero && key == "chinese")
			{
				GdipCreateFontFamilyFromName("Microsoft YaHei", IntPtr.Zero, out clone);
			}
			if (clone == IntPtr.Zero)
			{
				GdipCreateFontFamilyFromName("Segoe UI", IntPtr.Zero, out clone);
			}
		}
		families[key] = (clone, collection);
		return clone;
	}

	private static bool Supports(IntPtr family, string text)
	{
		if (family == IntPtr.Zero)
		{
			return false;
		}
		Dictionary<IntPtr, Dictionary<char, bool>> glyphs = Context.Glyphs;
		if (!glyphs.TryGetValue(family, out var value))
		{
			value = (glyphs[family] = new Dictionary<char, bool>());
		}
		StringBuilder stringBuilder = null;
		HashSet<char> hashSet = null;
		string text2 = text;
		foreach (char c in text2)
		{
			if (!char.IsWhiteSpace(c) && !char.IsControl(c) && !value.ContainsKey(c))
			{
				if (stringBuilder == null)
				{
					stringBuilder = new StringBuilder();
					hashSet = new HashSet<char>();
				}
				if (hashSet.Add(c))
				{
					stringBuilder.Append(c);
				}
			}
		}
		if (stringBuilder != null)
		{
			string text3 = stringBuilder.ToString();
			StringBuilder stringBuilder2 = new StringBuilder(32);
			GdipGetFamilyName(family, stringBuilder2, 0);
			IntPtr intPtr = CreateCompatibleDC(IntPtr.Zero);
			IntPtr intPtr2 = CreateFontW(-16, 0, 0, 0, 400, 0u, 0u, 0u, 1u, 0u, 0u, 0u, 0u, stringBuilder2.ToString());
			if (intPtr == IntPtr.Zero || intPtr2 == IntPtr.Zero)
			{
				if (intPtr2 != IntPtr.Zero)
				{
					DeleteObject(intPtr2);
				}
				if (intPtr != IntPtr.Zero)
				{
					DeleteDC(intPtr);
				}
				return false;
			}
			IntPtr obj = SelectObject(intPtr, intPtr2);
			ushort[] array = new ushort[text3.Length];
			try
			{
				uint glyphIndicesW = GetGlyphIndicesW(intPtr, text3, text3.Length, array, 1u);
				for (int j = 0; j < text3.Length; j++)
				{
					value[text3[j]] = glyphIndicesW != uint.MaxValue && array[j] != ushort.MaxValue;
				}
			}
			finally
			{
				SelectObject(intPtr, obj);
				DeleteObject(intPtr2);
				DeleteDC(intPtr);
			}
		}
		text2 = text;
		foreach (char c2 in text2)
		{
			if (!char.IsWhiteSpace(c2) && !char.IsControl(c2) && (!value.TryGetValue(c2, out var value2) || !value2))
			{
				return false;
			}
		}
		return true;
	}

	private static float Text(IntPtr g, string text, Rect rect, float size, string font, int color, AppearanceTheme theme, bool bold = false, bool wrap = false, bool fit = false, bool glow = false, bool center = false, bool outline = false, bool bottom = false, bool middle = false, bool inkCenter = false, int[] gradient = null)
	{
		if (rect.W <= 0f || rect.H <= 0f || string.IsNullOrEmpty(text))
		{
			return 0f;
		}
		IntPtr intPtr = FontFamily(font, theme);
		if (intPtr == IntPtr.Zero)
		{
			return 0f;
		}
		if (!Supports(intPtr, text))
		{
			IntPtr intPtr2 = FontFamily("japanese", theme);
			intPtr = (Supports(intPtr2, text) ? intPtr2 : FontFamily("symbols", theme));
		}
		if (GdipCreateFont(intPtr, Math.Max(8f, size), bold ? 1 : 0, 2, out var font2) != 0)
		{
			GdipCreateFont(intPtr, Math.Max(8f, size), 0, 2, out font2);
		}
		if (font2 == IntPtr.Zero)
		{
			return 0f;
		}
		GdipCreateSolidFill(color, out var brush);
		GdipCreateStringFormat((!wrap) ? 4096 : 0, 0, out var format);
		GdipSetStringFormatTrimming(format, 3);
		if (center)
		{
			GdipSetStringFormatAlign(format, 1);
		}
		if (bottom)
		{
			GdipSetStringFormatLineAlign(format, 2);
		}
		else if (middle)
		{
			GdipSetStringFormatLineAlign(format, 1);
		}
		float result = size * 1.3f;
		int fitted2;
		int lines2;
		if (wrap | fit)
		{
			Rect rect2 = (wrap ? rect : new Rect(0f, 0f, 1000000f, 1000000f));
			for (float num = size; num > 9f; num -= 0.5f)
			{
				GdipMeasureString(g, text, -1, font2, ref rect2, format, out var bounds, out var fitted, out var lines);
				if (fitted >= text.Length && bounds.H <= rect.H && bounds.W <= rect.W && lines <= ((!wrap) ? 1 : 2))
				{
					break;
				}
				GdipDeleteFont(font2);
				if (GdipCreateFont(intPtr, Math.Max(9f, num - 0.5f), bold ? 1 : 0, 2, out font2) != 0)
				{
					GdipCreateFont(intPtr, Math.Max(9f, num - 0.5f), 0, 2, out font2);
				}
			}
			GdipMeasureString(g, text, -1, font2, ref rect2, format, out var bounds2, out fitted2, out lines2);
			result = bounds2.H;
		}
		try
		{
			if (gradient != null && gradient.Length >= 2)
			{
				Rect rect3 = new Rect(0f, 0f, 1000000f, 1000000f);
				GdipMeasureString(g, text, -1, font2, ref rect3, format, out var bounds3, out lines2, out fitted2);
				float num2 = Math.Min(rect.W, Math.Max(1f, bounds3.W));
				Rect rect4 = new Rect(center ? (rect.X + (rect.W - num2) / 2f) : rect.X, rect.Y, num2, rect.H);
				float[] array = new float[gradient.Length];
				for (int i = 0; i < array.Length; i++)
				{
					array[i] = (float)i / (float)(array.Length - 1);
				}
				if (GdipCreateLineBrushFromRect(ref rect4, gradient[0], gradient[^1], 0, 0, out var brush2) == 0)
				{
					GdipSetLinePresetBlend(brush2, gradient, array, gradient.Length);
					GdipDeleteBrush(brush);
					brush = brush2;
				}
			}
			if (inkCenter)
			{
				GdipCreatePath(0, out var path);
				try
				{
					GdipGetFontSize(font2, out var size2);
					GdipGetFontStyle(font2, out var style);
					if (GdipAddPathString(path, text, -1, intPtr, style, size2, ref rect, format) == 0 && GdipGetPathWorldBounds(path, out var bounds4, IntPtr.Zero, IntPtr.Zero) == 0 && bounds4.W > 0f && bounds4.H > 0f)
					{
						float dx = rect.X + rect.W / 2f - bounds4.X - bounds4.W / 2f;
						float dy = rect.Y + rect.H / 2f - bounds4.Y - bounds4.H / 2f;
						GdipCreateMatrix2(1f, 0f, 0f, 1f, dx, dy, out var matrix);
						try
						{
							GdipTransformPath(path, matrix);
						}
						finally
						{
							GdipDeleteMatrix(matrix);
						}
						if (glow)
						{
							GdipCreatePen1((color & 0xFFFFFF) | ((int)((double)((uint)color >> 24) * 0.14) << 24), Math.Clamp(size2 * 0.09f, 1.2f, 2.4f), 2, out var pen);
							try
							{
								GdipDrawPath(g, pen, path);
							}
							finally
							{
								GdipDeletePen(pen);
							}
						}
						GdipFillPath(g, brush, path);
						return result;
					}
				}
				finally
				{
					GdipDeletePath(path);
				}
			}
			if (glow | outline)
			{
				GdipCreateSolidFill(outline ? ((int)((double)((uint)color >> 24) * 0.65) << 24) : ((color & 0xFFFFFF) | ((int)((double)((uint)color >> 24) * 0.14) << 24)), out var brush3);
				try
				{
					float num3 = (outline ? Math.Clamp(size * 0.035f, 1f, 2f) : Math.Clamp(size * 0.045f, 0.6f, 1.2f));
					for (int j = 0; j < 4; j++)
					{
						Point point = ((j < 2) ? new Point((j == 0) ? (0f - num3) : num3, 0f) : new Point(0f, (j == 2) ? (0f - num3) : num3));
						Rect rect5 = new Rect(rect.X + point.X, rect.Y + point.Y, rect.W, rect.H);
						GdipDrawString(g, text, -1, font2, ref rect5, format, brush3);
					}
				}
				finally
				{
					GdipDeleteBrush(brush3);
				}
			}
			GdipDrawString(g, text, -1, font2, ref rect, format, brush);
			return result;
		}
		finally
		{
			GdipDeleteStringFormat(format);
			GdipDeleteBrush(brush);
			GdipDeleteFont(font2);
		}
	}

	private static void DrawImage(IntPtr g, string file, Rect dest, double opacity = 100.0, bool mirror = false, double focusX = 50.0, double focusY = 50.0, bool contain = false, bool retain = true, PackArtworkFrame frame = null)
	{
		if (dest.W <= 0f || dest.H <= 0f)
		{
			return;
		}
		IntPtr intPtr;
		bool owned;
		string runtimeKey = RuntimeGameImages.NormalizeAssetPath(file);
		if (runtimeKey.StartsWith("game:jacket:small:", StringComparison.OrdinalIgnoreCase) && Context == ExportContext && Context.SourceImageLimit == 0 && !PresentationState.Gameplay)
		{
			// Full B30 export: stream the large game jacket one at a time; the bitmap is
			// owned by this draw call and disposed in the finally block below.
			runtimeKey = "game:jacket:large:" + runtimeKey.Substring("game:jacket:small:".Length);
		}
		if (runtimeKey.StartsWith("game:", StringComparison.OrdinalIgnoreCase) && !file.StartsWith("game:", StringComparison.OrdinalIgnoreCase))
		{
			// Virtual pack path under the config root: prefer live game artwork and fall back
			// to the on-disk placeholder if the game asset is unavailable.
			if (!TryResolveRuntimeImage(runtimeKey, out intPtr, out owned) || intPtr == IntPtr.Zero)
			{
				if (runtimeKey.StartsWith("game:jacket:large:", StringComparison.OrdinalIgnoreCase))
				{
					runtimeKey = "game:jacket:small:" + runtimeKey.Substring("game:jacket:large:".Length);
					if (TryResolveRuntimeImage(runtimeKey, out intPtr, out owned) && intPtr != IntPtr.Zero)
					{
						goto Resolved;
					}
				}
				IntPtr placeholder = IntPtr.Zero;
				if (file.Contains("packs", StringComparison.OrdinalIgnoreCase))
				{
					string placeholderPath = AppearanceStore.SafePath("appearance/builtin/pack-placeholder.png");
					if (!string.IsNullOrEmpty(placeholderPath) && File.Exists(placeholderPath))
					{
						placeholder = Image(placeholderPath, false, out owned);
						intPtr = placeholder;
					}
				}
				if (intPtr == IntPtr.Zero)
				{
					return;
				}
			}
		}
		else if (!TryResolveRuntimeImage(runtimeKey, out intPtr, out owned))
		{
			intPtr = Image(file, retain, out owned);
		}
		else if (intPtr == IntPtr.Zero && runtimeKey.StartsWith("game:jacket:large:", StringComparison.OrdinalIgnoreCase))
		{
			string smallKey = "game:jacket:small:" + runtimeKey.Substring("game:jacket:large:".Length);
			if (TryResolveRuntimeImage(smallKey, out intPtr, out owned))
			{
				if (intPtr == IntPtr.Zero)
				{
					return;
				}
			}
		}
		else if (intPtr == IntPtr.Zero)
		{
			return;
		}
	Resolved:
		if (intPtr == IntPtr.Zero)
		{
			return;
		}
		try
		{
			GdipGetImageWidth(intPtr, out var w);
			GdipGetImageHeight(intPtr, out var h);
			float num = 1f;
			float num2 = 1f;
			if ((Context.Preview || Context.SourceImageLimit > 0) && Context.OriginalSizes.TryGetValue(intPtr, out (uint, uint) value))
			{
				num = (float)w / (float)value.Item1;
				num2 = (float)h / (float)value.Item2;
				(w, h) = value;
			}
			float num3 = ((frame == null) ? 0f : ((float)((double)w * frame.X / 100.0)));
			float num4 = ((frame == null) ? 0f : ((float)((double)h * frame.Y / 100.0)));
			float num5 = ((frame == null) ? ((float)w) : ((float)((double)w * frame.Width / 100.0)));
			float num6 = ((frame == null) ? ((float)h) : ((float)((double)h * frame.Height / 100.0)));
			if (frame != null)
			{
				focusX = frame.FocusX;
				focusY = frame.FocusY;
			}
			float num7 = num5;
			float num8 = num6;
			float num9 = dest.W / dest.H;
			if (contain)
			{
				float num10 = Math.Min(dest.W / num7, dest.H / num8);
				float num11 = num7 * num10;
				float num12 = num8 * num10;
				dest = new Rect(dest.X + (dest.W - num11) / 2f, dest.Y + (dest.H - num12) / 2f, num11, num12);
			}
			else if (num7 / num8 > num9)
			{
				num7 = num8 * num9;
			}
			else
			{
				num8 = num7 / num9;
			}
			float num13 = num3 + (num5 - num7) * (float)(focusX / 100.0);
			float num14 = num4 + (num6 - num8) * (float)(focusY / 100.0);
			Point[] points = ((!mirror) ? new Point[3]
			{
				new Point(dest.X, dest.Y),
				new Point(dest.X + dest.W, dest.Y),
				new Point(dest.X, dest.Y + dest.H)
			} : new Point[3]
			{
				new Point(dest.X + dest.W, dest.Y),
				new Point(dest.X, dest.Y),
				new Point(dest.X + dest.W, dest.Y + dest.H)
			});
			GdipCreateImageAttributes(out var attributes);
			Matrix matrix = new Matrix
			{
				M00 = 1f,
				M11 = 1f,
				M22 = 1f,
				M33 = (float)(opacity / 100.0),
				M44 = 1f
			};
			GdipSetImageAttributesColorMatrix(attributes, 1, 1, ref matrix, IntPtr.Zero, 0);
			try
			{
				GdipDrawImagePointsRect(g, intPtr, points, 3, num13 * num, num14 * num2, num7 * num, num8 * num2, 2, attributes, IntPtr.Zero, IntPtr.Zero);
			}
			finally
			{
				GdipDisposeImageAttributes(attributes);
			}
		}
		finally
		{
			if (owned)
			{
				GdipDisposeImage(intPtr);
			}
		}
	}

	private static bool TryResolveRuntimeImage(string file, out IntPtr bitmap, out bool owned)
	{
		bitmap = IntPtr.Zero;
		owned = false;
		if (string.IsNullOrEmpty(file))
		{
			return false;
		}
		string key = RuntimeGameImages.NormalizeAssetPath(file);
		if (!key.StartsWith("game:", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		return RuntimeGameImages.TryResolve(key, out bitmap, out owned);
	}

	private static void RoundedClip(IntPtr g, int w, int h, float r)
	{
		GdipCreatePath(0, out var path);
		float num = r * 2f;
		GdipAddPathArc(path, 0f, 0f, num, num, 180f, 90f);
		GdipAddPathArc(path, (float)w - num, 0f, num, num, 270f, 90f);
		GdipAddPathArc(path, (float)w - num, (float)h - num, num, num, 0f, 90f);
		GdipAddPathArc(path, 0f, (float)h - num, num, num, 90f, 90f);
		GdipClosePathFigure(path);
		GdipSetClipPath(g, path, 0);
		GdipDeletePath(path);
	}

	private static IntPtr Bitmap(int w, int h, out IntPtr g)
	{
		Check(GdipCreateBitmapFromScan0(w, h, 0, 2498570, IntPtr.Zero, out var bitmap), "bitmap");
		int num = GdipGetImageGraphicsContext(bitmap, out g);
		if (num != 0)
		{
			DisposeBitmap(bitmap);
			Check(num, "graphics");
		}
		GdipSetSmoothingMode(g, 4);
		GdipSetInterpolationMode(g, 7);
		GdipSetTextRenderingHint(g, 4);
		GdipGraphicsClear(g, 0);
		return bitmap;
	}

	private static void Background(IntPtr g, AppearanceTheme theme, Dictionary<string, AppearanceLayer> layers, int w, int h)
	{
		AppearanceLayer appearanceLayer = layers["bg"];
		if (!appearanceLayer.Visible)
		{
			return;
		}
		bool retain = layers != theme.State.B30;
		Rect rect = new Rect(0f, 0f, w, h);
		if (layers == theme.State.B30 && theme.State.Canvas["b30"].BackgroundStyle == "infalsus")
		{
			Fill(g, rect, Color("#101822", appearanceLayer.Opacity / 100.0));
			DrawImage(g, AppearanceStore.SafePath("appearance/builtin/b30-scene.png"), rect, appearanceLayer.Opacity, mirror: false, 50.0, 50.0, contain: false, retain: false);
			Fill(g, rect, Color("#0D1520", appearanceLayer.Opacity / 100.0 * 0.22));
			DrawImage(g, AppearanceStore.SafePath("appearance/builtin/b30-grid.png"), rect, appearanceLayer.Opacity * 0.13, mirror: false, 50.0, 50.0, contain: false, retain: false);
			float h2 = (float)((double)h * theme.State.Canvas["b30"].HeaderHeight / 100.0);
			DrawImage(g, AppearanceStore.SafePath("appearance/builtin/b30-triangles.png"), new Rect((float)w * 0.02f, 0f, (float)w * 0.96f, h2), appearanceLayer.Opacity * 0.25, mirror: false, 50.0, 50.0, contain: false, retain: false);
			return;
		}
		string text = AppearanceStore.ImageFile("bg", theme);
		if (text != null)
		{
			double num = appearanceLayer.Scale / 100.0;
			DrawImage(g, text, new Rect((float)((double)w * (1.0 - num) * appearanceLayer.X / 100.0), (float)((double)h * (1.0 - num) * appearanceLayer.Y / 100.0), (float)((double)w * num), (float)((double)h * num)), appearanceLayer.Opacity, mirror: false, appearanceLayer.X, appearanceLayer.Y, contain: false, retain);
			return;
		}
		Rect rect2 = rect;
		GdipCreateLineBrushFromRect(ref rect2, Color("#242337", appearanceLayer.Opacity / 100.0), Color(theme.State.Accent, appearanceLayer.Opacity / 100.0), 0, 0, out var brush);
		try
		{
			GdipFillRectangle(g, brush, 0f, 0f, w, h);
		}
		finally
		{
			GdipDeleteBrush(brush);
		}
	}

	private static SongTitlePlacement Header(IntPtr g, AppearanceTheme theme, Dictionary<string, AppearanceLayer> layers, int w, int h, string name, string rating, string delta, bool b30, double deltaAge = 1.0, SongTitleBadge songTitle = null)
	{
		SongTitlePlacement result = null;
		GdipSaveGraphics(g, out var state);
		GdipSetClipRect(g, 0f, 0f, w, h, 1);
		try
		{
			bool flag = theme.Preset == "compact";
			AppearanceLayer appearanceLayer = layers["art"];
			if (appearanceLayer.Visible)
			{
				double num = (b30 ? Math.Min(flag ? 0.25 : 0.32, Math.Max(0.08, 1.0 - appearanceLayer.X / 100.0)) : Math.Min(0.46, Math.Max(0.08, 1.0 - appearanceLayer.X / 100.0)));
				DrawImage(g, AppearanceStore.ImageFile("art", theme), new Rect((float)((double)w * appearanceLayer.X / 100.0), (float)((double)h * appearanceLayer.Y / 100.0), (float)((double)w * num * appearanceLayer.Scale / 100.0), (float)((double)h * appearanceLayer.Scale / 100.0)), appearanceLayer.Opacity, appearanceLayer.Mirror, 50.0, 50.0, contain: true, !b30);
			}
			if (!b30 && theme.State.Canvas["overlay"].OverlayStyle == "infalsus")
			{
				HudFrame(g, theme, w, h);
			}
			(string, string, string, float)[] array = new (string, string, string, float)[2]
			{
				("name", "PLAYER", name, 24f),
				("rating", "POTENTIAL", rating, flag ? 31f : 42f)
			};
			for (int i = 0; i < array.Length; i++)
			{
				(string, string, string, float) tuple = array[i];
				AppearanceLayer appearanceLayer2 = layers[tuple.Item1];
				if (!appearanceLayer2.Visible)
				{
					continue;
				}
				float num2 = (float)((double)w * appearanceLayer2.X / 100.0);
				float num3 = (float)((double)h * appearanceLayer2.Y / 100.0);
				float num4 = (float)h / (b30 ? 155f : 170f);
				AppearanceCanvas appearanceCanvas = theme.State.Canvas[b30 ? "b30" : "overlay"];
				float num5 = (b30 ? 1f : ((float)(appearanceCanvas.TextScale / 100.0)));
				float num6 = (b30 ? (11f * num4) : ((appearanceCanvas.PreserveFontSize ? 9f : (11f * num4)) * num5));
				float num7 = Math.Min((float)w - num2, (float)w * 0.72f);
				float num8 = (b30 ? ((float)(((appearanceLayer2.FontSize > 0.0) ? appearanceLayer2.FontSize : ((double)(tuple.Item4 * num4))) * appearanceLayer2.Scale / 100.0)) : OverlayFontSize(theme, tuple.Item1, h));
				foreach (KeyValuePair<string, AppearanceLayer> layer in layers)
				{
					if (layer.Key != "bg" && layer.Key != "art" && layer.Key != "delta" && layer.Key != tuple.Item1 && layer.Value.Visible && layer.Value.X > appearanceLayer2.X && Math.Abs(layer.Value.Y - appearanceLayer2.Y) * (double)h / 100.0 < (double)(num8 + num6 * 2f))
					{
						num7 = Math.Min(num7, (float)((layer.Value.X - appearanceLayer2.X) * (double)w / 100.0) - (float)(b30 ? 24 : 8));
					}
				}
				Text(g, tuple.Item2, new Rect(num2, num3, num7, num6 * 1.5f), num6, "geometric", Color(appearanceLayer2.Color, appearanceLayer2.Opacity / 100.0 * 0.7), theme);
				Rect rect = new Rect(num2, num3 + num6 * 1.35f, num7, Math.Max(0f, (float)h - num3 - num6 * 1.35f));
				if (tuple.Item1 == "name")
				{
					result = ProfileName(g, theme, name, rect, num8, appearanceLayer2, songTitle, b30, outline: false, b30);
				}
				else
				{
					Text(g, tuple.Item3, rect, num8, appearanceLayer2.Font, Color(appearanceLayer2.Color, appearanceLayer2.Opacity / 100.0), theme, bold: true, wrap: false, b30);
				}
			}
			if (!b30)
			{
				OverlayDelta(g, theme, layers, w, h, delta, deltaAge);
			}
			return result;
		}
		finally
		{
			GdipRestoreGraphics(g, state);
		}
	}

	private static void OverlayDelta(IntPtr g, AppearanceTheme theme, Dictionary<string, AppearanceLayer> layers, int w, int h, string delta, double deltaAge)
	{
		if (!string.IsNullOrEmpty(delta) && layers.TryGetValue("delta", out var value) && value.Visible)
		{
			RatingDeltaPhase ratingDeltaPhase = RatingDeltaEffect.Phase(deltaAge);
			float size = OverlayFontSize(theme, "delta", h);
			float num = (float)((double)w * value.X / 100.0);
			float num2 = (float)((double)h * value.Y / 100.0 + ratingDeltaPhase.OffsetY);
			double num3 = ratingDeltaPhase.Opacity * value.Opacity / 100.0;
			if (num3 > 0.0)
			{
				string hex = ((delta.StartsWith("-") || delta.StartsWith("−")) ? "#FF9898" : value.Color);
				float val = (float)w - num - 4f;
				Text(g, delta, new Rect(num, num2, Math.Max(0f, val), Math.Max(0f, (float)h - num2)), size, value.Font, Color(hex, num3), theme, bold: true, wrap: false, fit: false, glow: true);
			}
		}
	}

	internal static IntPtr OverlayDeltaFrame(IntPtr background, AppearanceTheme theme, int w, int h, string delta, double age, SongTitlePlacement title = null, double titleAge = 0.0, PackBackgroundBadge packBackground = null, IntPtr foreground = default(IntPtr), double backgroundAge = 0.0)
	{
		RuntimeGameImages.EnterRender();
		try
		{
		lock (Gate)
		{
			using (new RenderScope(OverlayContext))
			{
				Ready(theme);
				Check(GdipCloneBitmapAreaI(0, 0, w, h, 2498570, background, out var clone), "overlay base clone");
				IntPtr graphics = IntPtr.Zero;
				bool flag = false;
				try
				{
					Check(GdipGetImageGraphicsContext(clone, out graphics), "overlay delta graphics");
					GdipSetSmoothingMode(graphics, 4);
					GdipSetInterpolationMode(graphics, 7);
					GdipSetTextRenderingHint(graphics, 4);
					if (theme.State.Canvas["overlay"].OverlayStyle == "infalsus")
					{
						HudClip(graphics, w, h);
					}
					else
					{
						RoundedClip(graphics, w, h, Math.Min(16f, (float)h / 8f));
					}
					if (foreground != IntPtr.Zero)
					{
						AppearanceLayer appearanceLayer = theme.State.Overlay["bg"];
						if (appearanceLayer.Visible)
						{
							PackBackgroundMotion(graphics, packBackground, w, h, appearanceLayer.Opacity / 100.0, backgroundAge);
						}
						GdipDrawImageRectI(graphics, foreground, 0, 0, w, h);
					}
					OverlayDelta(graphics, theme, theme.State.Overlay, w, h, delta, age);
					SongTitleShine(graphics, title, titleAge);
					flag = true;
					return clone;
				}
				finally
				{
					if (graphics != IntPtr.Zero)
					{
						GdipDeleteGraphics(graphics);
					}
					if (!flag)
					{
						DisposeBitmap(clone);
					}
				}
			}
		}
		}
		finally
		{
			RuntimeGameImages.ExitRender();
		}
	}

	public static (int Width, int Height) OverlayDimensions(AppearanceTheme theme)
	{
		AppearanceCanvas appearanceCanvas = theme.State.Canvas["overlay"];
		return (Width: (int)Math.Round((double)appearanceCanvas.Width * appearanceCanvas.PanelScale / 100.0), Height: (int)Math.Round((double)appearanceCanvas.Height * appearanceCanvas.PanelScale / 100.0));
	}

	public static float OverlayFontSize(AppearanceTheme theme, string key, int height)
	{
		AppearanceLayer appearanceLayer = theme.State.Overlay[key];
		AppearanceCanvas appearanceCanvas = theme.State.Canvas["overlay"];
		float num = key switch
		{
			"delta" => 16, 
			"name" => 24, 
			"rating" => 38, 
			_ => 18, 
		};
		double num2 = ((appearanceLayer.FontSize > 0.0) ? appearanceLayer.FontSize : ((double)num));
		if (!appearanceCanvas.PreserveFontSize)
		{
			num2 *= (double)height / 88.0;
		}
		return (float)(num2 * appearanceLayer.Scale / 100.0 * appearanceCanvas.TextScale / 100.0);
	}

	public static IntPtr Overlay(string name, string rating, string delta, int requestedWidth = 0, int requestedHeight = 0, double deltaAge = 1.0)
	{
		return OverlayFrame(AppearanceStore.Current, name, rating, delta, requestedWidth, requestedHeight, deltaAge);
	}

	public static IntPtr OverlayFrame(AppearanceTheme theme, string name, string rating, string delta, int requestedWidth = 0, int requestedHeight = 0, double deltaAge = 1.0, SongTitleBadge songTitle = null)
	{
		SongTitlePlacement titlePlacement;
		return OverlayBaseFrame(theme, name, rating, delta, requestedWidth, requestedHeight, deltaAge, songTitle, out titlePlacement);
	}

	internal static IntPtr OverlayBaseFrame(AppearanceTheme theme, string name, string rating, string delta, int requestedWidth, int requestedHeight, double deltaAge, SongTitleBadge songTitle, out SongTitlePlacement titlePlacement, PackBackgroundBadge packBackground = null, int component = 0)
	{
		titlePlacement = null;
		RuntimeGameImages.EnterRender();
		try
		{
		lock (Gate)
		{
			using (new RenderScope(OverlayContext))
			{
				Ready(theme);
				var (w, num) = OverlayDimensions(theme);
				if (requestedWidth > 0 && requestedHeight > 0)
				{
					w = requestedWidth;
					num = requestedHeight;
				}
				IntPtr intPtr = Bitmap(w, num, out var g);
				bool flag = false;
				try
				{
					bool flag2 = theme.State.Canvas["overlay"].OverlayStyle == "infalsus";
					if (flag2)
					{
						HudClip(g, w, num);
					}
					else
					{
						RoundedClip(g, w, num, Math.Min(16f, (float)num / 8f));
					}
					PackBackgroundBadge packBackgroundBadge = packBackground ?? PackBackgrounds.Equipped(theme);
					if (component != 2)
					{
						if (packBackgroundBadge.Tier.Length > 0)
						{
							PackBackgroundPaint(g, theme, packBackgroundBadge, w, num, b30: false, component == 0);
						}
						else if (flag2)
						{
							HudBackground(g, theme, w, num);
						}
						else
						{
							Background(g, theme, theme.State.Overlay, w, num);
						}
					}
					if (component != 1)
					{
						titlePlacement = Header(g, theme, theme.State.Overlay, w, num, name, rating, delta, b30: false, deltaAge, songTitle ?? SongTitles.Equipped(theme));
					}
					flag = true;
					return intPtr;
				}
				finally
				{
					GdipDeleteGraphics(g);
					if (!flag)
					{
						DisposeBitmap(intPtr);
					}
				}
			}
		}
		}
		finally
		{
			RuntimeGameImages.ExitRender();
		}
	}

	public static bool SaveOverlay(string file, string name, string rating, string delta = "", double deltaAge = 1.0)
	{
		IntPtr image = Overlay(name, rating, delta, 0, 0, deltaAge);
		try
		{
			Guid encoder = Png;
			return GdipSaveImageToFile(image, file, ref encoder, IntPtr.Zero) == 0;
		}
		finally
		{
			DisposeBitmap(image);
		}
	}

	public static bool ExportB30(string file, string name, double rating, List<ChartRating> charts, bool jackets, DateTimeOffset? generatedAt = null)
	{
		return SaveB30(file, name, rating, charts, jackets, generatedAt, AppearanceStore.Current, 0);
	}

	internal static bool ExportB30Snapshot(string file, string name, double rating, List<ChartRating> charts, bool jackets, DateTimeOffset time, AppearanceTheme theme)
	{
		return SaveB30(file, name, rating, charts, jackets, time, theme, 0);
	}

	private static bool SaveB30(string file, string name, double rating, List<ChartRating> charts, bool jackets, DateTimeOffset? generatedAt, AppearanceTheme theme, int previewWidth)
	{
		RenderContext renderContext = ((previewWidth > 0) ? PreviewContext : ExportContext);
		RuntimeGameImages.EnterRender();
		try
		{
		lock (renderContext.Gate)
		{
			using (new RenderScope(renderContext))
			{
				Ready(theme);
				AppearanceCanvas appearanceCanvas = theme.State.Canvas["b30"];
				int width = appearanceCanvas.Width;
				int height = appearanceCanvas.Height;
				float num = (float)((double)height * appearanceCanvas.HeaderHeight / 100.0);
				DateTimeOffset time = generatedAt ?? DateTimeOffset.Now;
				int num2 = B30FooterHeight(appearanceCanvas);
				int count = ((appearanceCanvas.B30Style == "arc" && appearanceCanvas.ShowOverflow) ? 39 : 30);
				SongTitleBadge songTitle = SongTitles.Equipped(theme);
				PackBackgroundBadge packBackgroundBadge = PackBackgrounds.Equipped(theme);
				string text = JsonSerializer.Serialize(new
				{
					songTitle = songTitle,
					packBackground = packBackgroundBadge,
					canvas = appearanceCanvas,
					layers = theme.State.B30,
					Preset = theme.Preset,
					Art = theme.State.Art,
					Bg = theme.State.Bg,
					Accent = theme.State.Accent,
					TitleLanguage = theme.State.TitleLanguage,
					Images = theme.Images,
					Fonts = theme.Fonts,
					name = name,
					rating = rating.ToString("F4"),
					time = (appearanceCanvas.ExportTimestamp ? B30Timestamp(time) : null),
					totalCharts = charts.Count,
					charts = from c in charts.Take(count)
						select new
						{
							SongId = c.SongId,
							Difficulty = c.Difficulty,
							Score = c.Score,
							Constant = c.Constant,
							PaceValue = c.PaceValue,
							Rating = c.Rating,
							IsFC = c.IsFC,
							IsPM = c.IsPM,
							title = ChartTitle(c.SongId, theme),
							artist = ChartArtist(c.SongId, theme),
							jacket = SongInfoCache.GetBaseName(c.SongId)
						}
				});
				if (previewWidth == 0 && Exports.TryGetValue(jackets, out var value) && value.Key == text)
				{
					try
					{
						File.WriteAllBytes(file, value.Png);
						return true;
					}
					catch (IOException)
					{
						return false;
					}
					catch (UnauthorizedAccessException)
					{
						return false;
					}
				}
				int num3 = ((previewWidth > 0) ? Math.Min(width, previewWidth) : width);
				int num4 = ((previewWidth > 0) ? ((int)Math.Round((double)((height + num2) * num3) / (double)width)) : (height + num2));
				IntPtr image = Bitmap(num3, num4, out var g);
				try
				{
					if (previewWidth > 0)
					{
						Check(GdipScaleWorldTransform(g, (float)num3 / (float)width, (float)num4 / (float)(height + num2), 0), "preview scale");
					}
					if (appearanceCanvas.B30Style == "arc")
					{
						ArcB30(g, theme, width, height + num2, name, rating, charts, jackets, songTitle);
					}
					else
					{
						Background(g, theme, theme.State.B30, width, height);
						PackBackgroundPaint(g, theme, packBackgroundBadge, width, (int)num, b30: true);
						Header(g, theme, theme.State.B30, width, (int)num, name, rating.ToString("F3"), "", b30: true, 1.0, songTitle);
						int columns = appearanceCanvas.Columns;
						int num5 = (int)Math.Ceiling(30.0 / (double)columns);
						float num6 = (float)width * 0.018f;
						float num7 = appearanceCanvas.Gap;
						float num8 = ((float)width - 2f * num6 - (float)(columns - 1) * num7) / (float)columns;
						float num9 = ((float)height - num - num6 - (float)(num5 - 1) * num7) / (float)num5;
						float num10 = (float)(appearanceCanvas.CardScale / 100.0);
						float num11 = Math.Min(num8 / 360f, num9 / 260f) * num10;
						for (int num12 = 0; num12 < 30; num12++)
						{
							float num13 = num6 + (float)(num12 % columns) * (num8 + num7);
							float num14 = num + (float)(num12 / columns) * (num9 + num7);
							Fill(g, new Rect(num13, num14, num8, num9), Color("#111B29", 0.92));
							if (num12 >= charts.Count)
							{
								Text(g, "#" + (num12 + 1) + "  —", new Rect(num13 + 12f, num14 + 12f, num8 - 24f, num9 - 24f), 22f * num11, appearanceCanvas.CardFont, Color("#A6B0C8"), theme);
								continue;
							}
							ChartRating chartRating = charts[num12];
							string text2 = ChartTitle(chartRating.SongId, theme);
							string text3 = ChartArtist(chartRating.SongId, theme);
							float num15 = num8 * 0.025f;
							float num16 = (jackets ? Math.Min(num8 * 0.46f, num9 - 2f * num15) : 0f);
							float num17 = num13 + num15 + (jackets ? (num16 + num15) : 0f);
							float num18 = num13 + num8 - num15 - num17;
							if (jackets)
							{
								string file2 = AppearanceStore.SafePath("jacket/" + SongInfoCache.GetBaseName(chartRating.SongId) + ".png");
								Rect rect = new Rect(num13 + num15, num14 + (num9 - num16) / 2f, num16, num16);
								DrawImage(g, file2, rect, 100.0, mirror: false, 50.0, 50.0, contain: true, retain: false);
								GdipSaveGraphics(g, out var state);
								GdipSetClipRect(g, num13, num14, num8, num9, 1);
								try
								{
									JacketBadges(g, rect, chartRating, appearanceCanvas, theme);
								}
								finally
								{
									GdipRestoreGraphics(g, state);
								}
							}
							float num19 = Math.Min(num18 / 170f, (num9 - 2f * num15) / 210f) * num10;
							Text(g, "#" + (num12 + 1) + "   " + chartRating.Rating.ToString("F3"), new Rect(num17, num14 + num15, num18, 30f * num19), 20f * num19, appearanceCanvas.CardFont, Color("#FFFFFF"), theme, bold: true);
							float num20 = num14 + num15 + 34f * num19;
							Text(g, text2, new Rect(num17, num20, num18, 48f * num19), 19f * num19, appearanceCanvas.CardFont, Color(appearanceCanvas.CardColor), theme, bold: true, wrap: true);
							float num21 = num14 + num9 - num15 - 78f * num19;
							float y = num14 + num9 - num15 - 49f * num19;
							float y2 = num14 + num9 - num15 - 16f * num19;
							float num22 = num20 + 48f * num19;
							Text(g, text3, new Rect(num17, num22, num18, Math.Max(0f, num21 - num22 - 3f * num19)), 12f * num19 * (float)(appearanceCanvas.ArtistScale / 100.0), appearanceCanvas.CardFont, Color("#BBC6DC"), theme, bold: false, wrap: true);
							string text4;
							if (chartRating.Difficulty == "Forbidden")
							{
								text4 = "FBD";
							}
							else if (chartRating.Difficulty == "Ultimate")
							{
								text4 = "ULT";
							}
							else
							{
								text4 = ((chartRating.Difficulty == "Evolved") ? "EVO" : "MIN");
							}
							string text5 = (jackets ? "" : ((appearanceCanvas.JacketGrades ? ("  " + ChartBadge.Grade(chartRating.Score)) : "") + (appearanceCanvas.JacketClearStates ? ("  " + ChartBadge.Clear(chartRating)) : "")));
							Text(g, text4 + " " + chartRating.Constant.ToString(CultureInfo.InvariantCulture) + text5, new Rect(num17, num21, num18, 26f * num19), 14f * num19 * (float)(appearanceCanvas.DifficultyScale / 100.0), appearanceCanvas.CardFont, Color(ChartBadge.DifficultyColor(chartRating.Difficulty)), theme, bold: true, wrap: false, fit: true);
							Text(g, chartRating.Score.ToString("N0"), new Rect(num17, y, num18, 30f * num19), 20f * num19 * (float)(appearanceCanvas.ScoreScale / 100.0), appearanceCanvas.CardFont, Color(appearanceCanvas.CardColor), theme, bold: true, wrap: false, fit: true);
							Text(g, "DIVE " + chartRating.PaceValue.ToString("+0;-0;0"), new Rect(num17, y2, num18, 16f * num19), 11f * num19, appearanceCanvas.CardFont, Color("#AAB4CD"), theme);
						}
					}
					if (num2 > 0)
					{
						B30Footer(g, theme, width, height, num2, time, appearanceCanvas.B30Style == "arc");
					}
					Guid encoder = Png;
					bool flag = GdipSaveImageToFile(image, file, ref encoder, IntPtr.Zero) == 0;
					if (previewWidth == 0)
					{
						Exports.Remove(jackets);
					}
					if (((previewWidth == 0) & flag) && new FileInfo(file).Length <= 8388608)
					{
						byte[] array = File.ReadAllBytes(file);
						if (Exports.Values.Sum((CachedExport e) => e.Png.Length) + array.Length > 8388608)
						{
							Exports.Clear();
						}
						Exports[jackets] = new CachedExport
						{
							Key = text,
							Png = array
						};
					}
					return flag;
				}
				finally
				{
					GdipDeleteGraphics(g);
					DisposeBitmap(image);
				}
			}
		}
		}
		finally
		{
			RuntimeGameImages.ExitRender();
		}
	}

	public static int B30FooterHeight(AppearanceCanvas canvas)
	{
		if (!canvas.ExportTimestamp)
		{
			return 0;
		}
		return (int)Math.Clamp(Math.Round((double)canvas.Width * 0.034), 32.0, 120.0);
	}

	public static string B30Timestamp(DateTimeOffset time)
	{
		return time.ToString("yyyy/MM/dd HH:mm:ss 'UTC'zzz", CultureInfo.InvariantCulture);
	}

	private static void B30Footer(IntPtr g, AppearanceTheme theme, int w, int contentHeight, int footer, DateTimeOffset time, bool arc)
	{
		float num = (float)w * 0.03f;
		if (!arc)
		{
			Fill(g, new Rect(0f, contentHeight, w, footer), Color("#101923"));
		}
		Lines(g, Color("#CED5E7", arc ? 0.65 : 0.25), Math.Max(0.8f, (float)w / 1800f), new Point(num, contentHeight), new Point((float)w - num, contentHeight));
		string text = "FrozenRA @ " + B30Timestamp(time);
		Text(g, text, new Rect(num, (float)contentHeight + (float)footer * 0.22f, (float)w - 2f * num, (float)footer * 0.72f), Math.Clamp((float)w * 0.015f, 12f, 42f), "geometric", Color("#F5F2FC"), theme, bold: true, wrap: false, fit: true, glow: false, center: true, outline: true);
	}

	private static IntPtr RoundPath(Rect r, float radius)
	{
		GdipCreatePath(0, out var path);
		float num = radius * 2f;
		GdipAddPathArc(path, r.X, r.Y, num, num, 180f, 90f);
		GdipAddPathArc(path, r.X + r.W - num, r.Y, num, num, 270f, 90f);
		GdipAddPathArc(path, r.X + r.W - num, r.Y + r.H - num, num, num, 0f, 90f);
		GdipAddPathArc(path, r.X, r.Y + r.H - num, num, num, 90f, 90f);
		GdipClosePathFigure(path);
		return path;
	}

	private static void RoundPanel(IntPtr g, Rect r, float radius, int fill, int border, float width)
	{
		IntPtr path = RoundPath(r, radius);
		GdipCreateSolidFill(fill, out var brush);
		GdipCreatePen1(border, width, 2, out var pen);
		try
		{
			GdipFillPath(g, brush, path);
			GdipDrawPath(g, pen, path);
		}
		finally
		{
			GdipDeleteBrush(brush);
			GdipDeletePen(pen);
			GdipDeletePath(path);
		}
	}

	private static void ArcBackground(IntPtr g, AppearanceTheme theme, int w, int h)
	{
		AppearanceLayer appearanceLayer = theme.State.B30["bg"];
		if (!appearanceLayer.Visible)
		{
			return;
		}
		Fill(g, new Rect(0f, 0f, w, h), Color("#101923", appearanceLayer.Opacity / 100.0));
		string text = ((theme.State.Canvas["b30"].BackgroundStyle == "existing") ? AppearanceStore.ImageFile("bg", theme) : null);
		if (text == null)
		{
			text = AppearanceStore.SafePath("appearance/builtin/b30-scene.png");
		}
		int num = 64;
		int num2 = Math.Max(32, (int)Math.Ceiling((double)h * 64.0 / (double)w));
		IntPtr image = Bitmap(num, num2, out var g2);
		try
		{
			double num3 = appearanceLayer.Scale / 100.0;
			DrawImage(g2, text, new Rect((float)((double)num * (1.0 - num3) * appearanceLayer.X / 100.0), (float)((double)num2 * (1.0 - num3) * appearanceLayer.Y / 100.0), (float)((double)num * num3), (float)((double)num2 * num3)), 100.0, appearanceLayer.Mirror, appearanceLayer.X, appearanceLayer.Y, contain: false, retain: false);
			Point[] points = new Point[3]
			{
				new Point(0f, 0f),
				new Point(w, 0f),
				new Point(0f, h)
			};
			GdipCreateImageAttributes(out var attributes);
			Matrix matrix = new Matrix
			{
				M00 = 1f,
				M11 = 1f,
				M22 = 1f,
				M33 = (float)(appearanceLayer.Opacity / 100.0 * 0.92),
				M44 = 1f
			};
			try
			{
				GdipSetImageAttributesColorMatrix(attributes, 1, 1, ref matrix, IntPtr.Zero, 0);
				GdipDrawImagePointsRect(g, image, points, 3, 0f, 0f, num, num2, 2, attributes, IntPtr.Zero, IntPtr.Zero);
			}
			finally
			{
				GdipDisposeImageAttributes(attributes);
			}
		}
		finally
		{
			GdipDeleteGraphics(g2);
			DisposeBitmap(image);
		}
		DrawImage(g, AppearanceStore.SafePath("appearance/builtin/b30-grid.png"), new Rect(0f, 0f, w, h), appearanceLayer.Opacity * 0.08, mirror: false, 50.0, 50.0, contain: false, retain: false);
		DrawImage(g, AppearanceStore.SafePath("appearance/builtin/b30-triangles.png"), new Rect((float)w * 0.02f, 0f, (float)w * 0.96f, (float)h * 0.15f), appearanceLayer.Opacity * 0.18, mirror: false, 50.0, 50.0, contain: false, retain: false);
		Rect rect = new Rect(0f, 0f, w, h);
		GdipCreateLineBrushFromRect(ref rect, Color("#0A1521", appearanceLayer.Opacity / 100.0 * 0.2), Color("#142032", appearanceLayer.Opacity / 100.0 * 0.32), 1, 0, out var brush);
		try
		{
			GdipFillRectangle(g, brush, 0f, 0f, w, h);
		}
		finally
		{
			GdipDeleteBrush(brush);
		}
	}

	private static void ArcProfile(IntPtr g, AppearanceTheme theme, int w, int header, string name, double rating, List<ChartRating> charts, SongTitleBadge songTitle)
	{
		Dictionary<string, AppearanceLayer> b = theme.State.B30;
		AppearanceLayer appearanceLayer = b["art"];
		float num = (float)w / 1800f;
		if (appearanceLayer.Visible)
		{
			float num2 = (float)((double)w * appearanceLayer.X / 100.0);
			float num3 = (float)((double)header * appearanceLayer.Y / 100.0);
			float num4 = (float)((double)w * 0.12 * appearanceLayer.Scale / 100.0);
			Point[] points = new Point[4]
			{
				new Point(num2 + num4 / 2f, num3),
				new Point(num2 + num4, num3 + num4 / 2f),
				new Point(num2 + num4 / 2f, num3 + num4),
				new Point(num2, num3 + num4 / 2f)
			};
			GdipSaveGraphics(g, out var state);
			GdipCreatePath(0, out var path);
			try
			{
				GdipAddPathPolygon(path, points, 4);
				GdipSetClipPath(g, path, 1);
				DrawImage(g, AppearanceStore.ImageFile("art", theme), new Rect(num2, num3, num4, num4), appearanceLayer.Opacity, appearanceLayer.Mirror, 50.0, 50.0, contain: false, retain: false);
			}
			finally
			{
				GdipRestoreGraphics(g, state);
				GdipDeletePath(path);
			}
			Polygon(g, points, Color("#FFFFFF", 0.75), 1.5f * num);
			Rect rect = new Rect(num2 + num4 * 0.38f, num3 + num4 * 0.76f, num4 * 0.78f, 43f * num);
			RoundPanel(g, rect, 8f * num, Color("#9964B8", 0.88), Color("#EDC9FF", 0.7), num);
			Text(g, rating.ToString("F3", CultureInfo.InvariantCulture), rect, 30f * num, "oxanium", Color("#FFFFFF"), theme, bold: true, wrap: false, fit: true, glow: false, center: true);
		}
		AppearanceLayer appearanceLayer2 = b["name"];
		AppearanceLayer appearanceLayer3 = b["rating"];
		if (appearanceLayer2.Visible)
		{
			float num5 = (float)((double)w * appearanceLayer2.X / 100.0);
			float num6 = (float)((double)header * appearanceLayer2.Y / 100.0);
			float num7 = Math.Max(0f, (float)w - num5 - 24f * num);
			if (appearanceLayer3.Visible && appearanceLayer3.X > appearanceLayer2.X)
			{
				num7 = Math.Min(num7, (float)((double)w * (appearanceLayer3.X - appearanceLayer2.X) / 100.0) - 24f * num);
			}
			float size = (float)(((appearanceLayer2.FontSize > 0.0) ? appearanceLayer2.FontSize : ((double)(72f * num))) * appearanceLayer2.Scale / 100.0);
			Text(g, "PLAYER", new Rect(num5, num6, num7, 30f * num), 22f * num, "geometric", Color(appearanceLayer2.Color, appearanceLayer2.Opacity / 100.0), theme, bold: true, wrap: false, fit: false, glow: false, center: false, outline: true);
			ProfileName(g, theme, name, new Rect(num5, num6 + 31f * num, num7, Math.Max(0f, (float)header - num6 - 31f * num)), size, appearanceLayer2, songTitle, fit: true, outline: true, stillImage: true);
		}
		if (appearanceLayer3.Visible)
		{
			float num8 = (float)((double)w * appearanceLayer3.X / 100.0);
			float num9 = (float)((double)header * appearanceLayer3.Y / 100.0);
			float w2 = Math.Max(0f, (float)w - num8 - 36f * num);
			float num10 = (float)(((appearanceLayer3.FontSize > 0.0) ? appearanceLayer3.FontSize : ((double)(48f * num))) * appearanceLayer3.Scale / 100.0);
			float num11 = num10 * 1.42f;
			double num12 = charts.Take(30).DefaultIfEmpty(new ChartRating()).Average((ChartRating c) => c.Rating);
			string[] array = new string[2]
			{
				"PTT : " + rating.ToString("F4", CultureInfo.InvariantCulture),
				"B30 Avg : " + num12.ToString("F4", CultureInfo.InvariantCulture)
			};
			foreach (string text in array)
			{
				Text(g, text, new Rect(num8, num9, w2, num11), num10, appearanceLayer3.Font, Color(appearanceLayer3.Color, appearanceLayer3.Opacity / 100.0), theme, bold: false, wrap: false, fit: true, glow: false, center: false, outline: true);
				num9 += num11;
			}
		}
	}

	private static void ArcSection(IntPtr g, AppearanceTheme theme, int w, float y, float height, string title)
	{
		float num = (float)w / 1800f;
		float y2 = y + height * 0.5f;
		Lines(g, Color("#FFFFFF", 0.6), 1.2f * num, new Point((float)w * 0.03f, y2), new Point((float)w * 0.29f, y2));
		Lines(g, Color("#FFFFFF", 0.6), 1.2f * num, new Point((float)w * 0.71f, y2), new Point((float)w * 0.97f, y2));
		Text(g, title, new Rect((float)w * 0.29f, y + height * 0.1f, (float)w * 0.42f, height * 0.88f), height * 0.57f, "oxanium", Color("#AEECF5"), theme, bold: true, wrap: false, fit: true, glow: false, center: true, outline: true);
	}

	private static void InfCardPanel(IntPtr g, Rect r, float unit, string difficulty)
	{
		Point[] points = new Point[7]
		{
			new Point(r.X + 10f * unit, r.Y),
			new Point(r.X + r.W - 8f * unit, r.Y),
			new Point(r.X + r.W, r.Y + 8f * unit),
			new Point(r.X + r.W, r.Y + r.H - 10f * unit),
			new Point(r.X + r.W - 10f * unit, r.Y + r.H),
			new Point(r.X, r.Y + r.H),
			new Point(r.X, r.Y + 10f * unit)
		};
		Polygon(g, points, Color("#182731", 0.96));
		Polygon(g, points, Color("#92D5E2", 0.36), 1.1f * unit);
		Polygon(g, new Point[5]
		{
			new Point(r.X + 10f * unit, r.Y + 1f),
			new Point(r.X + 43f * unit, r.Y + 1f),
			new Point(r.X + 12f * unit, r.Y + 32f * unit),
			new Point(r.X + 1f, r.Y + 32f * unit),
			new Point(r.X + 1f, r.Y + 11f * unit)
		}, Color("#86DFEB", 0.22));
		Lines(g, Color("#8FE5ED", 0.85), 1.8f * unit, new Point(r.X + 14f * unit, r.Y + unit), new Point(r.X + r.W * 0.66f, r.Y + unit));
		Lines(g, Color(difficulty, 0.8), 1.8f * unit, new Point(r.X + r.W * 0.66f, r.Y + unit), new Point(r.X + r.W - 10f * unit, r.Y + unit));
		Lines(g, Color("#9AEAF2", 0.78), unit, new Point(r.X + r.W - 2f * unit, r.Y + r.H - 28f * unit), new Point(r.X + r.W - 2f * unit, r.Y + r.H - 12f * unit), new Point(r.X + r.W - 12f * unit, r.Y + r.H - 2f * unit), new Point(r.X + r.W - 28f * unit, r.Y + r.H - 2f * unit));
	}

	private static void ArcClearMark(IntPtr g, Rect badge, string clear, float unit, AppearanceTheme theme)
	{
		string hex = ((clear == "PD") ? "#FF8DD7" : "#BFA3FF");
		(float, double)[] array = new (float, double)[3]
		{
			(10f, 0.07),
			(6f, 0.14),
			(3f, 0.35)
		};
		for (int i = 0; i < array.Length; i++)
		{
			(float, double) tuple = array[i];
			Stroke(g, new Rect(badge.X + 1f, badge.Y + 1f, badge.W - 2f, badge.H - 2f), Color(hex, tuple.Item2), tuple.Item1 * unit);
		}
		RoundPanel(g, badge, 4f * unit, Color((clear == "PD") ? "#4B1E45" : "#382956", 0.98), Color(hex), 1.8f * unit);
		Text(g, clear, badge, 23f * unit, "oxanium", Color("#FFF6FE"), theme, bold: true, wrap: false, fit: true, glow: true, center: true, outline: false, bottom: false, middle: true, inkCenter: true);
	}

	private static void ArcCard(IntPtr g, AppearanceTheme theme, Rect card, ChartRating chart, int rank, bool jackets)
	{
		AppearanceCanvas appearanceCanvas = theme.State.Canvas["b30"];
		float num = card.W / 550f;
		float num2 = (float)(appearanceCanvas.CardScale / 100.0);
		float num3 = 8f * num;
		string text = ((chart == null) ? "#ACA2B7" : ChartBadge.DifficultyColor(chart.Difficulty));
		InfCardPanel(g, card, num, text);
		if (chart == null)
		{
			Text(g, "#" + rank + "  —", new Rect(card.X + num3, card.Y + num3, card.W - 2f * num3, card.H - 2f * num3), 25f * num, appearanceCanvas.CardFont, Color("#B3C5D9"), theme);
			return;
		}
		float num4 = (jackets ? Math.Min(card.H - 2f * num3, card.W * 0.29f) : 0f);
		float num5 = card.X + num3 + (jackets ? (num4 + 8f * num) : 0f);
		float num6 = card.X + card.W - num3 - num5;
		if (jackets)
		{
			Rect rect = new Rect(card.X + num3, card.Y + (card.H - num4) / 2f, num4, num4);
			GdipSaveGraphics(g, out var state);
			IntPtr path = RoundPath(rect, 5f * num);
			try
			{
				GdipSetClipPath(g, path, 1);
				DrawImage(g, AppearanceStore.SafePath("jacket/" + SongInfoCache.GetBaseName(chart.SongId) + ".png"), rect, 100.0, mirror: false, 50.0, 50.0, contain: true, retain: false);
			}
			finally
			{
				GdipRestoreGraphics(g, state);
				GdipDeletePath(path);
			}
			JacketBadges(g, rect, chart, appearanceCanvas, theme, includeGrade: false);
		}
		float num7 = 25f * num;
		float num8 = 48f * num;
		float num9 = num * num2;
		Fill(g, new Rect(num5, card.Y + num3, num6 - num8, num7), Color(text, 0.3));
		Fill(g, new Rect(card.X + card.W - num3 - num8, card.Y + num3, num8, num7), Color((rank == 1) ? "#E8C54D" : "#324551"));
		string text2;
		if (chart.Difficulty == "Forbidden")
		{
			text2 = "FBD";
		}
		else if (chart.Difficulty == "Ultimate")
		{
			text2 = "ULT";
		}
		else
		{
			text2 = ((chart.Difficulty == "Evolved") ? "EVO" : "MIN");
		}
		Text(g, chart.Rating.ToString("F4", CultureInfo.InvariantCulture) + "  " + text2 + " [" + chart.Constant.ToString("0.0", CultureInfo.InvariantCulture) + "]", new Rect(num5 + 4f * num, card.Y + num3 + 3f * num, num6 - num8 - 6f * num, num7), 17f * num9 * (float)(appearanceCanvas.DifficultyScale / 125.0), appearanceCanvas.CardFont, Color("#FFFFFF"), theme, bold: true, wrap: false, fit: true, glow: false, center: false, outline: false, bottom: true);
		Text(g, "#" + rank, new Rect(card.X + card.W - num3 - num8, card.Y + num3 + 3f * num, num8, num7), 17f * num9, appearanceCanvas.CardFont, Color((rank == 1) ? "#25313A" : "#E5F3FA"), theme, bold: true, wrap: false, fit: true, glow: false, center: true, outline: false, bottom: true);
		float num10 = card.Y + num3 + num7 + 3f * num;
		float num11 = card.Y + card.H - num3 - 62f * num;
		float y = card.Y + card.H - num3 - 20f * num;
		float h = Math.Min(40f * num, Math.Max(18f * num, num11 - num10 - 28f * num));
		float num12 = Text(g, ChartTitle(chart.SongId, theme), new Rect(num5, num10, num6, h), 29f * num9, appearanceCanvas.CardFont, Color(appearanceCanvas.CardColor), theme, bold: true, wrap: false, fit: true);
		float num13 = num10 + num12 + num;
		Text(g, ChartArtist(chart.SongId, theme), new Rect(num5, num13, num6, Math.Max(0f, num11 - num13 - 2f * num)), 15f * num9 * (float)(appearanceCanvas.ArtistScale / 100.0), appearanceCanvas.CardFont, Color("#B5C9DA"), theme, bold: false, wrap: false, fit: true);
		float num14 = (appearanceCanvas.JacketGrades ? (76f * num) : 0f);
		Text(g, chart.Score.ToString("N0", CultureInfo.InvariantCulture), new Rect(num5, num11, num6 - num14, 43f * num), 32f * num9 * (float)(appearanceCanvas.ScoreScale / 100.0), appearanceCanvas.CardFont, Color(appearanceCanvas.CardColor), theme, bold: false, wrap: false, fit: true);
		if (appearanceCanvas.JacketGrades)
		{
			string text3 = ChartBadge.Grade(chart.Score);
			string hex;
			if (text3 == "EX+")
			{
				hex = "#C1AEFF";
			}
			else
			{
				hex = ((text3 == "EX") ? "#A2E1F0" : "#D8B6E8");
			}
			Text(g, text3, new Rect(card.X + card.W - num3 - num14, num11, num14, 43f * num), 31f * num9, "oxanium", Color(hex), theme, bold: true, wrap: false, fit: true, glow: true, center: true);
		}
		Text(g, "DIVE " + chart.PaceValue.ToString("+0;-0;0", CultureInfo.InvariantCulture), new Rect(num5, y, num6, 23f * num), 16f * num9, appearanceCanvas.CardFont, Color("#9DCADA"), theme, bold: true);
		string text4 = (appearanceCanvas.JacketClearStates ? ChartBadge.Clear(chart) : "");
		if (text4.Length > 0)
		{
			ArcClearMark(g, new Rect(card.X + card.W - num3 - 65f * num, card.Y + card.H - num3 - 30f * num, 65f * num, 30f * num), text4, num, theme);
		}
	}

	private static void ArcB30(IntPtr g, AppearanceTheme theme, int w, int fullHeight, string name, double rating, List<ChartRating> charts, bool jackets, SongTitleBadge songTitle)
	{
		AppearanceCanvas appearanceCanvas = theme.State.Canvas["b30"];
		int height = appearanceCanvas.Height;
		float num = (float)w / 1800f;
		float num2 = (float)w * 0.03f;
		float num3 = appearanceCanvas.Gap;
		float num4 = (float)height * (float)(appearanceCanvas.HeaderHeight / 100.0);
		float num5 = 84f * num;
		int columns = appearanceCanvas.Columns;
		bool flag = appearanceCanvas.ShowOverflow && charts.Count > 30;
		int num6 = (int)Math.Ceiling(30.0 / (double)columns);
		int num7 = (flag ? ((int)Math.Ceiling((double)Math.Min(9, charts.Count - 30) / (double)columns)) : 0);
		int num8 = num6 + num7;
		float num9 = ((float)w - 2f * num2 - (float)(columns - 1) * num3) / (float)columns;
		float num10 = ((float)height - num4 - num5 * (float)((!flag) ? 1 : 2) - num2 - num3 * (float)Math.Max(0, num8 - 2)) / (float)num8;
		ArcBackground(g, theme, w, fullHeight);
		PackBackgroundPaint(g, theme, PackBackgrounds.Equipped(theme), w, (int)num4, b30: true);
		ArcProfile(g, theme, w, (int)num4, name, rating, charts, songTitle);
		ArcSection(g, theme, w, num4, num5, "BEST 30");
		float num11 = num4 + num5;
		for (int i = 0; i < 30; i++)
		{
			ArcCard(g, theme, new Rect(num2 + (float)(i % columns) * (num9 + num3), num11 + (float)(i / columns) * (num10 + num3), num9, num10), (i < charts.Count) ? charts[i] : null, i + 1, jackets);
		}
		if (flag)
		{
			float num12 = num11 + (float)num6 * num10 + (float)(num6 - 1) * num3;
			ArcSection(g, theme, w, num12, num5, "OVER FLOW");
			num12 += num5;
			for (int j = 30; j < Math.Min(39, charts.Count); j++)
			{
				int num13 = j - 30;
				ArcCard(g, theme, new Rect(num2 + (float)(num13 % columns) * (num9 + num3), num12 + (float)(num13 / columns) * (num10 + num3), num9, num10), charts[j], j + 1, jackets);
			}
		}
	}

	[DllImport("gdiplus.dll", ExactSpelling = true)]
	private static extern int GdipSetLinePresetBlend(IntPtr brush, [In] int[] colors, [In] float[] positions, int count);

	private static void DrawCompletionMedal(IntPtr g, AppearanceTheme theme, CompletionMedal medal, Rect rect, float u)
	{
		float num = 8f * u;
		Lines(g, Color(medal.Color, 0.75), 1.4f * u, new Point(rect.X + num, rect.Y + 21f * u), new Point(rect.X + num, rect.Y + num), new Point(rect.X + 28f * u, rect.Y + num));
		Lines(g, Color("#A7F3FF", 0.7), 1.4f * u, new Point(rect.X + rect.W - 28f * u, rect.Y + rect.H - num), new Point(rect.X + rect.W - num, rect.Y + rect.H - num), new Point(rect.X + rect.W - num, rect.Y + rect.H - 21f * u));
		IntPtr family = FontFamily("completion-medal", theme);
		if (!Supports(family, medal.Glyph))
		{
			family = FontFamily("japanese", theme);
		}
		GdipCreatePath(0, out var path);
		GdipCreateStringFormat(4096, 0, out var format);
		try
		{
			Rect layout = new Rect(0f, 0f, 500f * u, 500f * u);
			if (GdipAddPathString(path, medal.Glyph, -1, family, 0, 76f * u, ref layout, format) != 0 || GdipGetPathWorldBounds(path, out var bounds, IntPtr.Zero, IntPtr.Zero) != 0 || bounds.W <= 0f || bounds.H <= 0f)
			{
				return;
			}
			float num2 = Math.Min((rect.W - 21f * u) / bounds.W, (rect.H - 15f * u) / bounds.H);
			float dx = rect.X + rect.W / 2f - num2 * (bounds.X + bounds.W / 2f);
			float dy = rect.Y + rect.H / 2f - num2 * (bounds.Y + bounds.H / 2f);
			GdipCreateMatrix2(num2, 0f, 0f, num2, dx, dy, out var matrix);
			try
			{
				GdipTransformPath(path, matrix);
			}
			finally
			{
				GdipDeleteMatrix(matrix);
			}
			(float, double)[] array = new (float, double)[3]
			{
				(10f, 0.06),
				(6f, 0.13),
				(2.4f, 0.35)
			};
			for (int i = 0; i < array.Length; i++)
			{
				(float, double) tuple = array[i];
				GdipCreatePen1(Color(medal.Color, tuple.Item2), tuple.Item1 * u, 2, out var pen);
				try
				{
					GdipDrawPath(g, pen, path);
				}
				finally
				{
					GdipDeletePen(pen);
				}
			}
			Rect rect2 = rect;
			GdipCreateLineBrushFromRect(ref rect2, Color("#FFFFFF"), Color(medal.Color), 1, 0, out var brush);
			try
			{
				GdipSetLinePresetBlend(brush, new int[4]
				{
					Color("#FFFFFF"),
					Color(medal.Color),
					Color("#F3FCFF"),
					Color(medal.Color)
				}, new float[4] { 0f, 0.38f, 0.62f, 1f }, 4);
				GdipFillPath(g, brush, path);
			}
			finally
			{
				GdipDeleteBrush(brush);
			}
		}
		finally
		{
			GdipDeleteStringFormat(format);
			GdipDeletePath(path);
		}
	}

	private static void CompletionTitle(IntPtr g, AppearanceTheme theme, CompletionView view, int width, float u, string localeFont)
	{
		Rect rect = new Rect(78f * u, 235f * u, (float)width - 156f * u, 65f * u);
		if (view.Medal == null)
		{
			Text(g, view.Title, rect, 43f * u, localeFont, Color("#AEECF5"), theme, bold: true, wrap: false, fit: true, glow: false, center: true, outline: false, bottom: false, middle: true, inkCenter: true);
			return;
		}
		float num = 84f * u;
		float num2 = 13f * u;
		float num3 = rect.W - num - num2;
		float num4 = 43f * u;
		float num5 = num3;
		IntPtr family = FontFamily(localeFont, theme);
		GdipCreateStringFormat(4096, 0, out var format);
		try
		{
			while (num4 >= 12f * u)
			{
				if (GdipCreateFont(family, num4, 1, 2, out var font) != 0)
				{
					GdipCreateFont(family, num4, 0, 2, out font);
				}
				if (font == IntPtr.Zero)
				{
					break;
				}
				try
				{
					Rect rect2 = new Rect(0f, 0f, 1000000f, 1000000f);
					GdipMeasureString(g, view.Title, -1, font, ref rect2, format, out var bounds, out var fitted, out var _);
					if (fitted >= view.Title.Length && bounds.W + 4f * u <= num3)
					{
						num5 = bounds.W + 4f * u;
						break;
					}
				}
				finally
				{
					GdipDeleteFont(font);
				}
				num4 -= 0.5f * u;
			}
		}
		finally
		{
			GdipDeleteStringFormat(format);
		}
		float num6 = ((float)width - num5 - num2 - num) / 2f;
		Text(g, view.Title, new Rect(num6, rect.Y, num5, rect.H), num4, localeFont, Color("#AEECF5"), theme, bold: true, wrap: false, fit: true, glow: false, center: true, outline: false, bottom: false, middle: true, inkCenter: true);
		DrawCompletionMedal(g, theme, view.Medal, new Rect(num6 + num5 + num2, 226f * u, num, num), u);
	}

	private static string CompletionColor(CompletionChart row)
	{
		if (!row.IsPM)
		{
			if (!row.IsFC)
			{
				if (!row.IsClear)
				{
					return "#ACBACA";
				}
				return "#9CE8EB";
			}
			return "#B699FF";
		}
		return "#FF8DD7";
	}

	private static void CompletionCard(IntPtr g, AppearanceTheme theme, Rect card, CompletionChart row)
	{
		AppearanceCanvas appearanceCanvas = theme.State.Canvas["b30"];
		float num = card.W / 550f;
		float num2 = 9f * num;
		string text = ChartBadge.DifficultyColor(row.Difficulty);
		string hex = CompletionColor(row);
		InfCardPanel(g, card, num, text);
		float num3 = card.H - 2f * num2;
		float num4 = card.X + num2 + num3 + 10f * num;
		float num5 = card.X + card.W - num2 - num4;
		Rect rect = new Rect(card.X + num2, card.Y + num2, num3, num3);
		GdipSaveGraphics(g, out var state);
		IntPtr path = RoundPath(rect, 5f * num);
		int sourceImageLimit = Context.SourceImageLimit;
		try
		{
			if (!Context.Preview)
			{
				Context.SourceImageLimit = 256;
			}
			GdipSetClipPath(g, path, 1);
			DrawImage(g, AppearanceStore.SafePath("jacket/" + row.BaseName + ".png"), rect, row.Played ? 100 : 48, mirror: false, 50.0, 50.0, contain: true, retain: false);
		}
		finally
		{
			Context.SourceImageLimit = sourceImageLimit;
			GdipRestoreGraphics(g, state);
			GdipDeletePath(path);
		}
		if (row.Played)
		{
			JacketBadges(g, rect, row.Chart, new AppearanceCanvas
			{
				JacketGrades = false,
				JacketClearStates = true,
				JacketGlow = appearanceCanvas.JacketGlow
			}, theme, includeGrade: false);
		}
		else
		{
			Stroke(g, rect, Color(text, 0.55), 2f * num);
		}
		string text2;
		if (row.Difficulty == "Forbidden")
		{
			text2 = "FBD";
		}
		else if (row.Difficulty == "Ultimate")
		{
			text2 = "ULT";
		}
		else
		{
			text2 = ((row.Difficulty == "Evolved") ? "EVO" : "MIN");
		}
		float num6 = 26f * num;
		float num7 = 88f * num;
		Fill(g, new Rect(num4, card.Y + num2, num5 - num7, num6), Color(text, 0.32));
		Fill(g, new Rect(num4 + num5 - num7, card.Y + num2, num7, num6), Color(hex, 0.2));
		Text(g, text2 + " [" + CompletionRecords.FormatConstant(row.Constant) + "]", new Rect(num4 + 4f * num, card.Y + num2 + 2f * num, num5 - num7 - 6f * num, num6), 18f * num, appearanceCanvas.CardFont, Color("#FFFFFF"), theme, bold: true, wrap: false, fit: true, glow: false, center: false, outline: false, bottom: true);
		string text3 = ((theme.InterfaceLanguage == "ja") ? "japanese" : "chinese");
		Text(g, row.Status, new Rect(num4 + num5 - num7, card.Y + num2 + 2f * num, num7, num6), 16f * num, (row.Played && row.IsClear) ? appearanceCanvas.CardFont : text3, Color(hex), theme, bold: true, wrap: false, fit: true, glow: false, center: true, outline: false, bottom: true);
		float num8 = card.Y + num2 + num6 + 4f * num;
		float num9 = card.Y + card.H - num2 - 66f * num;
		float h = Math.Min(42f * num, Math.Max(22f * num, num9 - num8 - 26f * num));
		float num10 = Text(g, row.Title, new Rect(num4, num8, num5, h), 28f * num, appearanceCanvas.CardFont, Color(row.Played ? "#F1F3FF" : "#ADC2CE"), theme, bold: true, wrap: false, fit: true);
		float num11 = num8 + num10 + num;
		Text(g, row.Artist, new Rect(num4, num11, num5, Math.Max(0f, num9 - num11 - 2f * num)), 15f * num, appearanceCanvas.CardFont, Color("#ADC2CE"), theme, bold: false, wrap: false, fit: true);
		float num12 = (row.Played ? (76f * num) : 0f);
		Text(g, row.Played ? row.Score.Value.ToString("N0", CultureInfo.InvariantCulture) : row.Status, new Rect(num4, num9, num5 - num12, 42f * num), row.Played ? (32f * num) : (25f * num), row.Played ? "oxanium" : text3, Color(row.Played ? "#F1F3FF" : "#879DAA"), theme, bold: false, wrap: false, fit: true);
		if (row.Played)
		{
			Text(g, row.Grade, new Rect(num4 + num5 - num12, num9, num12, 42f * num), 29f * num, "oxanium", Color((row.Grade == "EX+") ? "#D0B8FF" : "#A2E1F0"), theme, bold: true, wrap: false, fit: true, glow: true, center: true);
			Text(g, "DIVE " + row.Dive.Value.ToString("+0;-0;0", CultureInfo.InvariantCulture) + "  ·  PTT " + row.Rating.Value.ToString("F4", CultureInfo.InvariantCulture), new Rect(num4, card.Y + card.H - num2 - 20f * num, num5, 21f * num), 14f * num, appearanceCanvas.CardFont, Color("#9DCADA"), theme, bold: false, wrap: false, fit: true);
		}
	}

	private static void CompletionHeader(IntPtr g, AppearanceTheme theme, CompletionView view, int width)
	{
		float num = (float)width / 1800f;
		float num2 = 54f * num;
		float num3 = 38f * num;
		float num4 = 154f * num;
		Point[] points = new Point[4]
		{
			new Point(num2 + num4 / 2f, num3),
			new Point(num2 + num4, num3 + num4 / 2f),
			new Point(num2 + num4 / 2f, num3 + num4),
			new Point(num2, num3 + num4 / 2f)
		};
		GdipSaveGraphics(g, out var state);
		GdipCreatePath(0, out var path);
		try
		{
			GdipAddPathPolygon(path, points, 4);
			GdipSetClipPath(g, path, 1);
			DrawImage(g, AppearanceStore.ImageFile("art", theme), new Rect(num2, num3, num4, num4), 100.0, mirror: false, 50.0, 50.0, contain: false, retain: false);
		}
		finally
		{
			GdipRestoreGraphics(g, state);
			GdipDeletePath(path);
		}
		Polygon(g, points, Color("#B5E9F3", 0.7), 1.5f * num);
		Text(g, "PLAYER", new Rect(250f * num, 50f * num, 850f * num, 34f * num), 22f * num, "geometric", Color("#B6D6E0"), theme, bold: true);
		Text(g, view.PlayerName, new Rect(250f * num, 86f * num, 850f * num, 100f * num), 62f * num, theme.State.B30["name"].Font, Color("#FFFFFF"), theme, bold: true, wrap: false, fit: true);
		Text(g, "POTENTIAL", new Rect((float)width - 380f * num, 50f * num, 325f * num, 34f * num), 22f * num, "geometric", Color("#B6D6E0"), theme, bold: true);
		Text(g, view.RatingDisplay, new Rect((float)width - 380f * num, 86f * num, 325f * num, 100f * num), 68f * num, "oxanium", Color("#FFFFFF"), theme, bold: true, wrap: false, fit: true);
		string text = ((view.Language == "ja") ? "japanese" : "chinese");
		Rect rect = new Rect(54f * num, 224f * num, (float)width - 108f * num, 88f * num);
		if (!string.IsNullOrEmpty(view.PackArtwork))
		{
			DrawImage(g, AppearanceStore.SafePath(view.PackArtwork), rect, 100.0, mirror: false, 50.0, 50.0, contain: false, retain: false);
		}
		Fill(g, rect, Color("#101D29", 0.7));
		Lines(g, Color("#AEECF5", 0.75), 2f * num, new Point(rect.X, rect.Y), new Point(rect.X, rect.Y + rect.H));
		CompletionTitle(g, theme, view, width, num, text);
		CompletionCounts counts = view.Counts;
		(string, int, string)[] array = new (string, int, string)[5]
		{
			("Clear", counts.Clear, "#9CE8EB"),
			("EX", counts.EX, "#A2E1F0"),
			("EX+", counts.EXPlus, "#D0B8FF"),
			("FL", counts.FL, "#B699FF"),
			("PD", counts.PD, "#FF8DD7")
		};
		float num5 = 54f * num;
		float num6 = 18f * num;
		float num7 = ((float)width - 2f * num5 - 4f * num6) / 5f;
		for (int i = 0; i < array.Length; i++)
		{
			(string, int, string) tuple = array[i];
			Rect r = new Rect(num5 + (float)i * (num7 + num6), 330f * num, num7, 94f * num);
			InfCardPanel(g, r, num, tuple.Item3);
			Text(g, tuple.Item1, new Rect(r.X, r.Y + 7f * num, r.W, 30f * num), 22f * num, "oxanium", Color(tuple.Item3), theme, bold: true, wrap: false, fit: true, glow: false, center: true);
			Text(g, tuple.Item2 + " / " + counts.Total, new Rect(r.X, r.Y + 38f * num, r.W, 46f * num), 34f * num, "oxanium", Color("#F1F3FF"), theme, bold: true, wrap: false, fit: true, glow: false, center: true);
		}
		Text(g, CompletionRecords.Label(view.Language, "累计达成  ·  已游玩 ", "累積達成  ·  プレイ済み ", "Cumulative achievements  ·  Played ") + counts.Played + " / " + counts.Total + CompletionRecords.Label(view.Language, "  ·  EX 含 EX+，FL 含 PD", "  ·  EX は EX+、FL は PD を含む", "  ·  EX includes EX+; FL includes PD"), new Rect(54f * num, 438f * num, (float)width - 108f * num, 30f * num), 20f * num, text, Color("#B6C9D7"), theme, bold: false, wrap: false, fit: true, glow: false, center: true);
	}

	public static bool CompletionTable(string file, CompletionView view, AppearanceTheme theme, bool preview, DateTimeOffset? generatedAt = null)
	{
		RenderContext renderContext = (preview ? PreviewContext : ExportContext);
		RuntimeGameImages.EnterRender();
		try
		{
		lock (renderContext.Gate)
		{
			using (new RenderScope(renderContext))
			{
				Ready(theme);
				int num = (view.Charts.Count + 2) / 3;
				int num2 = Math.Max(820, 490 + num * 214 + 100);
				double num3 = (preview ? (5.0 / 9.0) : 1.0);
				IntPtr image = Bitmap((int)Math.Round(1800.0 * num3), (int)Math.Round((double)num2 * num3), out var g);
				try
				{
					if (preview)
					{
						Check(GdipScaleWorldTransform(g, (float)num3, (float)num3, 0), "completion preview scale");
					}
					ArcBackground(g, theme, 1800, num2);
					CompletionHeader(g, theme, view, 1800);
					for (int i = 0; i < view.Charts.Count; i++)
					{
						CompletionCard(g, theme, new Rect(54f + (float)(i % 3) * 574f, 490f + (float)(i / 3) * 214f, 544f, 184f), view.Charts[i]);
					}
					if (view.Charts.Count == 0)
					{
						Text(g, CompletionRecords.Label(view.Language, "没有符合筛选的谱面", "条件に一致する譜面がありません", "No matching charts"), new Rect(54f, 525f, 1692f, 160f), 48f, (view.Language == "ja") ? "japanese" : "chinese", Color("#ACC6D4"), theme, bold: true, wrap: false, fit: true, glow: false, center: true);
					}
					float num4 = num2 - 64;
					Lines(g, Color("#C6D7DF", 0.35), 1.2f, new Point(54f, num4), new Point(1746f, num4));
					Text(g, "FrozenRA @ " + B30Timestamp(generatedAt ?? DateTimeOffset.Now), new Rect(54f, num4 + 17f, 1692f, 36f), 23f, "chinese", Color("#D2DFE8"), theme, bold: true, wrap: false, fit: true, glow: false, center: true);
					Guid encoder = Png;
					return GdipSaveImageToFile(image, file, ref encoder, IntPtr.Zero) == 0;
				}
				finally
				{
					GdipDeleteGraphics(g);
					DisposeBitmap(image);
					if (!preview)
					{
						ClearPreviewImages(renderContext);
					}
				}
			}
		}
		}
		finally
		{
			RuntimeGameImages.ExitRender();
		}
	}

	internal static (float X, float Width) PackArtworkArea(AppearanceTheme theme, int w, int h, bool b30)
	{
		if (b30)
		{
			return (X: 0f, Width: w);
		}
		AppearanceLayer appearanceLayer = (b30 ? theme.State.B30 : theme.State.Overlay)["art"];
		if (!appearanceLayer.Visible || appearanceLayer.Opacity <= 0.0)
		{
			return (X: 0f, Width: w);
		}
		bool num = b30 && theme.State.Canvas["b30"].B30Style == "arc";
		bool flag = theme.Preset == "compact";
		float num2 = (float)((double)w * appearanceLayer.X / 100.0);
		float num3 = (float)((double)h * appearanceLayer.Y / 100.0);
		float num4 = (num ? ((float)((double)w * 0.12 * appearanceLayer.Scale / 100.0)) : ((float)((double)w * (b30 ? Math.Min(flag ? 0.25 : 0.32, Math.Max(0.08, 1.0 - appearanceLayer.X / 100.0)) : Math.Min(0.46, Math.Max(0.08, 1.0 - appearanceLayer.X / 100.0))) * appearanceLayer.Scale / 100.0)));
		float num5 = (num ? num4 : ((float)((double)h * appearanceLayer.Scale / 100.0)));
		if (num2 >= (float)w || num2 + num4 <= 0f || num3 >= (float)h || num3 + num5 <= 0f)
		{
			return (X: 0f, Width: w);
		}
		float num6 = Math.Clamp(num2, 0f, w);
		float num7 = Math.Clamp(num2 + num4, 0f, w);
		if (!(num6 >= (float)w - num7))
		{
			return (X: num7, Width: (float)w - num7);
		}
		return (X: 0f, Width: num6);
	}

	private static void PackBackgroundPaint(IntPtr g, AppearanceTheme theme, PackBackgroundBadge badge, int w, int h, bool b30, bool frozen = true)
	{
		AppearanceLayer appearanceLayer = (b30 ? theme.State.B30 : theme.State.Overlay)["bg"];
		if (badge == null || badge.Tier.Length == 0 || !appearanceLayer.Visible || appearanceLayer.Opacity <= 0.0)
		{
			return;
		}
		Rect rect = new Rect(0f, 0f, w, h);
		GdipSaveGraphics(g, out var state);
		try
		{
			GdipSetClipRect(g, 0f, 0f, w, h, 1);
			Fill(g, rect, Color("#101923", appearanceLayer.Opacity / 100.0));
			(float, float) tuple = PackArtworkArea(theme, w, h, b30);
			DrawImage(g, AppearanceStore.SafePath(badge.Artwork), new Rect(tuple.Item1, 0f, tuple.Item2, h), appearanceLayer.Opacity, mirror: false, 50.0, 50.0, contain: false, !b30, badge.Frame);
			double num = appearanceLayer.Opacity / 100.0;
			GdipCreateLineBrushFromRect(ref rect, Color("#071321", num * 0.66), Color("#071321", num * 0.3), 0, 0, out var brush);
			try
			{
				GdipFillRectangle(g, brush, 0f, 0f, w, h);
			}
			finally
			{
				GdipDeleteBrush(brush);
			}
			if (frozen && badge.Animated)
			{
				PackBackgroundMotion(g, badge, w, h, num, 2.4);
			}
		}
		finally
		{
			GdipRestoreGraphics(g, state);
		}
	}

	private static void PackBackgroundMotion(IntPtr g, PackBackgroundBadge badge, int w, int h, double opacity, double age)
	{
		if (badge == null || !badge.Animated || opacity <= 0.0)
		{
			return;
		}
		bool flag = badge.Tier == "prism";
		float num = (float)h / 88f;
		GdipSaveGraphics(g, out var state);
		try
		{
			GdipSetClipRect(g, 0f, 0f, w, h, 1);
			for (int i = 0; i < (flag ? 3 : 2); i++)
			{
				float num2 = (float)w * (flag ? 0.48f : 0.24f);
				float num3 = (float)((age + (double)i * 1.3) % 4.0 / 4.0 * (double)((float)w + num2 * 3f) - (double)(num2 * 2f));
				Rect rect = new Rect(num3, 0f, num2, h);
				string hex = ((!flag) ? "#A2C8FF" : (i switch
				{
					1 => "#FF9CD9", 
					0 => "#96EAFF", 
					_ => "#E2CCFF", 
				}));
				GdipCreateLineBrushFromRect(ref rect, 0, 0, 0, 0, out var brush);
				GdipSetLinePresetBlend(brush, new int[3]
				{
					0,
					Color(hex, opacity * (flag ? 0.42 : 0.24)),
					0
				}, new float[3] { 0f, 0.5f, 1f }, 3);
				GdipCreatePath(0, out var path);
				try
				{
					GdipAddPathPolygon(path, new Point[4]
					{
						new Point(num3 + (float)h * 0.4f, 0f),
						new Point(num3 + num2 + (float)h * 0.4f, 0f),
						new Point(num3 + num2 - (float)h * 0.4f, h),
						new Point(num3 - (float)h * 0.4f, h)
					}, 4);
					GdipFillPath(g, brush, path);
				}
				finally
				{
					GdipDeleteBrush(brush);
					GdipDeletePath(path);
				}
			}
			if (flag)
			{
				Rect rect2 = new Rect(0f, (float)h * 0.93f, w, (float)h * 0.07f);
				GdipCreateLineBrushFromRect(ref rect2, 0, 0, 0, 0, out var brush2);
				int[] array = new int[7];
				float[] array2 = new float[7];
				string[] array3 = new string[6] { "#FF7BAC", "#FFC273", "#C8FF96", "#78EFFF", "#9EA4FF", "#EB96FF" };
				double num4 = age * 1.5;
				int num5 = (int)num4 % 6;
				float num6 = (float)(num4 - Math.Floor(num4));
				for (int j = 0; j < 7; j++)
				{
					int num7 = Color(array3[(j + num5) % 6]);
					int num8 = Color(array3[(j + num5 + 1) % 6]);
					int num9 = (int)((float)((num7 >> 16) & 0xFF) * (1f - num6) + (float)((num8 >> 16) & 0xFF) * num6);
					int num10 = (int)((float)((num7 >> 8) & 0xFF) * (1f - num6) + (float)((num8 >> 8) & 0xFF) * num6);
					int num11 = (int)((float)(num7 & 0xFF) * (1f - num6) + (float)(num8 & 0xFF) * num6);
					array[j] = ((int)(opacity * 160.0) << 24) | (num9 << 16) | (num10 << 8) | num11;
					array2[j] = (float)j / 6f;
				}
				try
				{
					GdipSetLinePresetBlend(brush2, array, array2, 7);
					GdipFillRectangle(g, brush2, rect2.X, rect2.Y, rect2.W, rect2.H);
				}
				finally
				{
					GdipDeleteBrush(brush2);
				}
			}
			if (flag)
			{
				for (int k = 0; k < 7; k++)
				{
					double num12 = Math.Pow(Math.Max(0.0, Math.Sin(age * Math.PI + (double)k * 2.1)), 4.0);
					float num13 = (float)w * (0.08f + (float)k * 0.14f);
					float num14 = (float)h * (0.18f + (float)(k % 3) * 0.29f);
					float num15 = (float)((1.2 + 3.2 * num12) * (double)num);
					int color = Color((k % 2 == 0) ? "#EAFBFF" : "#FFC5E9", opacity * num12 * 0.75);
					Lines(g, color, Math.Max(0.7f, num * 0.65f), new Point(num13 - num15, num14), new Point(num13 + num15, num14));
					Lines(g, color, Math.Max(0.7f, num * 0.65f), new Point(num13, num14 - num15), new Point(num13, num14 + num15));
				}
			}
		}
		finally
		{
			GdipRestoreGraphics(g, state);
		}
	}

	private static SongTitlePlacement ProfileName(IntPtr g, AppearanceTheme theme, string name, Rect bounds, float size, AppearanceLayer layer, SongTitleBadge badge, bool fit, bool outline, bool stillImage = false)
	{
		if (badge == null || badge.Tier.Length == 0)
		{
			Text(g, name, bounds, size, layer.Font, Color(layer.Color, layer.Opacity / 100.0), theme, bold: true, wrap: false, fit, glow: false, center: false, outline);
			return null;
		}
		float num = Math.Min(bounds.H * 0.36f, size * 0.8f);
		float num2 = Math.Max(2f, size * 0.12f);
		if (num < 9f || bounds.W < 12f)
		{
			Text(g, name, bounds, size, layer.Font, Color(layer.Color, layer.Opacity / 100.0), theme, bold: true, wrap: false, fit: true, glow: false, center: false, outline);
			return null;
		}
		float num3 = Math.Max(0f, bounds.H - num - num2);
		float val = Text(g, name, new Rect(bounds.X, bounds.Y, bounds.W, num3), size, layer.Font, Color(layer.Color, layer.Opacity / 100.0), theme, bold: true, wrap: false, fit: true, glow: false, center: false, outline);
		Rect bounds2 = new Rect(bounds.X, bounds.Y + Math.Min(num3, val) + num2, bounds.W, num);
		SongTitlePlate(g, theme, badge, bounds2, layer.Font, layer.Opacity / 100.0);
		SongTitlePlacement songTitlePlacement = new SongTitlePlacement(bounds2.X, bounds2.Y, bounds2.W, bounds2.H, layer.Opacity / 100.0, badge.Tier);
		if (stillImage)
		{
			SongTitleShine(g, songTitlePlacement, 2.0);
		}
		return songTitlePlacement;
	}

	private static void SongTitlePlate(IntPtr g, AppearanceTheme theme, SongTitleBadge badge, Rect bounds, string font, double opacity)
	{
		if (!(bounds.W <= 0f) && !(bounds.H <= 0f) && badge.Tier.Length != 0)
		{
			string[] array = ((badge.Tier == "rainbow") ? RainbowTitleColors : GoldTitleColors);
			int[] array2 = new int[array.Length];
			for (int i = 0; i < array2.Length; i++)
			{
				array2[i] = Color(array[i], opacity);
			}
			float num = Math.Max(0.6f, bounds.H * 0.035f);
			float num2 = bounds.H * 0.22f;
			IntPtr path = RoundPath(bounds, Math.Max(2f, bounds.H * 0.13f));
			GdipCreateLineBrushFromRect(ref bounds, array2[0], array2[^1], 0, 0, out var brush);
			float[] array3 = new float[array2.Length];
			for (int j = 0; j < array3.Length; j++)
			{
				array3[j] = (float)j / (float)(array3.Length - 1);
			}
			GdipSetLinePresetBlend(brush, array2, array3, array2.Length);
			try
			{
				GdipFillPath(g, brush, path);
			}
			finally
			{
				GdipDeleteBrush(brush);
				GdipDeletePath(path);
			}
			Rect rect = new Rect(bounds.X + num, bounds.Y + num, bounds.W - 2f * num, bounds.H - 2f * num);
			IntPtr path2 = RoundPath(rect, Math.Max(1f, bounds.H * 0.1f));
			GdipCreateLineBrushFromRect(ref rect, 0, 0, 1, 0, out var brush2);
			string[] array4 = ((!(badge.Tier == "rainbow")) ? new string[3] { "#715333", "#211C23", "#4C3924" } : new string[3] { "#47334F", "#142D3D", "#292A44" });
			GdipSetLinePresetBlend(brush2, new int[3]
			{
				Color(array4[0], opacity),
				Color(array4[1], opacity),
				Color(array4[2], opacity)
			}, new float[3] { 0f, 0.52f, 1f }, 3);
			try
			{
				GdipFillPath(g, brush2, path2);
			}
			finally
			{
				GdipDeleteBrush(brush2);
				GdipDeletePath(path2);
			}
			Lines(g, Color(array[1], opacity * 0.65), num, new Point(bounds.X + num2, bounds.Y + num * 2f), new Point(bounds.X + bounds.W - num2, bounds.Y + num * 2f));
			Lines(g, Color(array[^1], opacity * 0.45), num, new Point(bounds.X + num2, bounds.Y + bounds.H - num * 2f), new Point(bounds.X + bounds.W - num2, bounds.Y + bounds.H - num * 2f));
			Text(g, badge.Text, new Rect(bounds.X + num2, bounds.Y, bounds.W - num2 * 2f, bounds.H), bounds.H * 0.68f, font, array2[1], theme, bold: true, wrap: false, fit: true, glow: false, center: true, outline: false, bottom: false, middle: true, inkCenter: true, array2);
		}
	}

	private static void SongTitleShine(IntPtr g, SongTitlePlacement p, double age)
	{
		if (p == null || p.Opacity <= 0.0)
		{
			return;
		}
		Rect r = new Rect(p.X, p.Y, p.Width, p.Height);
		bool flag = p.Tier == "rainbow";
		GdipSaveGraphics(g, out var state);
		IntPtr path = RoundPath(r, Math.Max(2f, p.Height * 0.13f));
		try
		{
			GdipSetClipPath(g, path, 1);
			for (int i = 0; i < ((!flag) ? 1 : 2); i++)
			{
				double num = (flag ? 3.0 : 2.5);
				double num2 = (age + (double)i * 1.5) % num / num;
				float num3 = p.Width * (flag ? 0.32f : 0.28f);
				float num4 = p.X + (float)num2 * (p.Width + num3 * 3f) - num3 * 2f;
				Rect rect = new Rect(num4, p.Y, num3, p.Height);
				string hex;
				if (flag)
				{
					hex = ((i == 0) ? "#80EDFF" : "#FFACEC");
				}
				else
				{
					hex = "#FFF0B5";
				}
				int num5 = Color(hex, p.Opacity * (flag ? 0.2 : 0.29));
				GdipCreateLineBrushFromRect(ref rect, 0, 0, 0, 0, out var brush);
				int[] colors = new int[3] { 0, num5, 0 };
				GdipSetLinePresetBlend(brush, colors, new float[3] { 0f, 0.5f, 1f }, 3);
				GdipCreatePath(0, out var path2);
				try
				{
					GdipAddPathPolygon(path2, new Point[4]
					{
						new Point(num4 + p.Height * 0.5f, p.Y),
						new Point(num4 + num3 + p.Height * 0.5f, p.Y),
						new Point(num4 + num3 - p.Height * 0.5f, p.Y + p.Height),
						new Point(num4 - p.Height * 0.5f, p.Y + p.Height)
					}, 4);
					GdipFillPath(g, brush, path2);
				}
				finally
				{
					GdipDeletePath(path2);
					GdipDeleteBrush(brush);
				}
			}
		}
		finally
		{
			GdipRestoreGraphics(g, state);
			GdipDeletePath(path);
		}
	}

	internal static void TrimIdleCaches()
	{
		// Called by RuntimeGameBridge on the Unity main thread while idle. Only caches
		// that are not being rendered are cleared; the next frame reloads what it needs.
		// Use TryEnter so a render thread waiting on the main thread for a runtime image
		// can never deadlock with this main-thread trim.
		if (System.Threading.Monitor.TryEnter(PreviewContext.Gate))
		{
			try
			{
				ClearContext(PreviewContext, clearPreviews: true);
			}
			finally
			{
				System.Threading.Monitor.Exit(PreviewContext.Gate);
			}
		}
		if (System.Threading.Monitor.TryEnter(ExportContext.Gate))
		{
			try
			{
				ClearContext(ExportContext, clearPreviews: true);
				Exports.Clear();
			}
			finally
			{
				System.Threading.Monitor.Exit(ExportContext.Gate);
			}
		}
		if (!DesktopOverlay.IsVisible)
		{
			if (System.Threading.Monitor.TryEnter(Gate))
			{
				try
				{
					ClearContext(OverlayContext, clearPreviews: false);
				}
				finally
				{
					System.Threading.Monitor.Exit(Gate);
				}
			}
		}
	}

}
