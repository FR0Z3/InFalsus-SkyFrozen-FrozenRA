using System;
using System.Runtime.InteropServices;
using System.Text;

namespace FrozenRA;

internal static class NativeWindow
{
	internal delegate bool WindowVisitor(IntPtr window, IntPtr parameter);

	internal delegate IntPtr WindowCallback(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

	internal struct Point
	{
		internal int X;

		internal int Y;
	}

	internal struct Size
	{
		internal int Width;

		internal int Height;
	}

	internal struct Rect
	{
		internal int Left;

		internal int Top;

		internal int Right;

		internal int Bottom;
	}

	internal struct BitmapData
	{
		internal uint Width;

		internal uint Height;

		internal int Stride;

		internal int Format;

		internal IntPtr Scan0;

		internal IntPtr Reserved;
	}

	internal struct Message
	{
		internal IntPtr Window;

		internal uint Id;

		internal IntPtr WParam;

		internal IntPtr LParam;

		internal uint Time;

		internal Point Point;

		internal uint Private;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct WindowClass
	{
		internal uint Size;

		internal uint Style;

		internal WindowCallback Callback;

		internal int ClassExtra;

		internal int WindowExtra;

		internal IntPtr Instance;

		internal IntPtr Icon;

		internal IntPtr Cursor;

		internal IntPtr Background;

		internal string Menu;

		internal string Class;

		internal IntPtr SmallIcon;
	}

	private struct BitmapInfo
	{
		internal uint HeaderSize;

		internal int Width;

		internal int Height;

		internal ushort Planes;

		internal ushort BitCount;

		internal uint Compression;

		internal uint ImageSize;

		internal int XResolution;

		internal int YResolution;

		internal uint Colors;

		internal uint ImportantColors;

		internal uint Palette;
	}

	[StructLayout(LayoutKind.Sequential, Pack = 1)]
	private struct Blend
	{
		internal byte Operation;

		internal byte Flags;

		internal byte Alpha;

		internal byte Format;
	}

	internal sealed class Surface : IDisposable
	{
		private IntPtr _dc;

		private IntPtr _bitmap;

		private IntPtr _previous;

		private IntPtr _pixels;

		internal readonly int Width;

		internal readonly int Height;

		private int _lastX = int.MinValue;

		private int _lastY = int.MinValue;

		private byte _lastAlpha;

		private bool _dirty = true;

		internal Surface(int width, int height)
		{
			Width = width;
			Height = height;
			try
			{
				_dc = CreateCompatibleDC(IntPtr.Zero);
				BitmapInfo info = new BitmapInfo
				{
					HeaderSize = 40u,
					Width = width,
					Height = -height,
					Planes = 1,
					BitCount = 32
				};
				_bitmap = CreateDIBSection(_dc, ref info, 0u, out _pixels, IntPtr.Zero, 0u);
				if (_dc == IntPtr.Zero || _bitmap == IntPtr.Zero || _pixels == IntPtr.Zero)
				{
					throw new InvalidOperationException("PTT 像素缓冲区分配失败");
				}
				_previous = SelectObject(_dc, _bitmap);
			}
			catch
			{
				Dispose();
				throw;
			}
		}

		internal void CopyFrom(byte[] pixels)
		{
			int num = checked(Width * Height * 4);
			if (pixels == null || pixels.Length != num)
			{
				throw new ArgumentException("Frame dimensions differ from the surface");
			}
			Marshal.Copy(pixels, 0, _pixels, num);
			_dirty = true;
		}

		internal byte[] CopyPixels()
		{
			byte[] array = new byte[checked(Width * Height * 4)];
			Marshal.Copy(_pixels, array, 0, array.Length);
			return array;
		}

		internal void Present(IntPtr window, int x, int y, byte alpha)
		{
			if (_dirty || x != _lastX || y != _lastY || alpha != _lastAlpha)
			{
				Point position = new Point
				{
					X = x,
					Y = y
				};
				Point origin = default;
				Size size = new Size
				{
					Width = Width,
					Height = Height
				};
				Blend blend = new Blend
				{
					Alpha = alpha,
					Format = 1
				};
				if (!UpdateLayeredWindow(window, IntPtr.Zero, ref position, ref size, _dc, ref origin, 0u, ref blend, 2u))
				{
					throw new InvalidOperationException("PTT 窗口更新失败");
				}
				_lastX = x;
				_lastY = y;
				_lastAlpha = alpha;
				_dirty = false;
			}
		}

		public void Dispose()
		{
			if (_dc != IntPtr.Zero && _previous != IntPtr.Zero)
			{
				SelectObject(_dc, _previous);
			}
			if (_bitmap != IntPtr.Zero)
			{
				DeleteObject(_bitmap);
			}
			if (_dc != IntPtr.Zero)
			{
				DeleteDC(_dc);
			}
			_dc = (_bitmap = (_previous = (_pixels = IntPtr.Zero)));
		}
	}

	[DllImport("user32.dll")]
	internal static extern bool EnumWindows(WindowVisitor visitor, IntPtr parameter);

	[DllImport("user32.dll")]
	internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	internal static extern int GetClassNameW(IntPtr window, StringBuilder name, int length);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern ushort RegisterClassExW(ref WindowClass value);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	internal static extern IntPtr GetModuleHandleW(string module);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	internal static extern IntPtr CreateWindowExW(uint extra, string cls, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	internal static extern bool UnregisterClassW(string cls, IntPtr instance);

	[DllImport("user32.dll")]
	internal static extern bool DestroyWindow(IntPtr window);

	[DllImport("user32.dll")]
	internal static extern bool IsWindow(IntPtr window);

	[DllImport("user32.dll")]
	internal static extern bool IsIconic(IntPtr window);

	[DllImport("user32.dll")]
	internal static extern bool GetClientRect(IntPtr window, out Rect rect);

	[DllImport("user32.dll")]
	internal static extern bool ClientToScreen(IntPtr window, ref Point point);

	[DllImport("user32.dll")]
	internal static extern bool GetCursorPos(out Point point);

	[DllImport("user32.dll")]
	internal static extern bool ShowWindow(IntPtr window, int command);

	[DllImport("user32.dll")]
	internal static extern IntPtr SetWindowLongPtrW(IntPtr window, int index, IntPtr value);

	[DllImport("user32.dll")]
	internal static extern IntPtr DefWindowProcW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

	[DllImport("user32.dll")]
	internal static extern bool PeekMessageW(out Message message, IntPtr window, uint first, uint last, uint remove);

	[DllImport("user32.dll")]
	internal static extern bool TranslateMessage(ref Message message);

	[DllImport("user32.dll")]
	internal static extern IntPtr DispatchMessageW(ref Message message);

	[DllImport("gdiplus.dll")]
	internal static extern int GdipBitmapLockBits(IntPtr image, ref Rect rect, int flags, int format, out BitmapData data);

	[DllImport("gdiplus.dll")]
	internal static extern int GdipBitmapUnlockBits(IntPtr image, ref BitmapData data);

	[DllImport("gdi32.dll")]
	private static extern IntPtr CreateCompatibleDC(IntPtr dc);

	[DllImport("gdi32.dll")]
	private static extern bool DeleteDC(IntPtr dc);

	[DllImport("gdi32.dll")]
	private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr pixels, IntPtr section, uint offset);

	[DllImport("gdi32.dll")]
	private static extern IntPtr SelectObject(IntPtr dc, IntPtr value);

	[DllImport("gdi32.dll")]
	private static extern bool DeleteObject(IntPtr value);

	[DllImport("user32.dll")]
	private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr destination, ref Point position, ref Size size, IntPtr source, ref Point origin, uint color, ref Blend blend, uint flags);

	internal static IntPtr Create(string className, WindowCallback callback)
	{
		IntPtr moduleHandleW = GetModuleHandleW(null);
		WindowClass value = new WindowClass
		{
			Size = (uint)Marshal.SizeOf<WindowClass>(),
			Callback = callback,
			Instance = moduleHandleW,
			Class = className
		};
		if (RegisterClassExW(ref value) == 0)
		{
			throw new InvalidOperationException("PTT 窗口类注册失败");
		}
		return CreateWindowExW(134742176u, className, "FrozenRA", 2147483648u, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, moduleHandleW, IntPtr.Zero);
	}
}
