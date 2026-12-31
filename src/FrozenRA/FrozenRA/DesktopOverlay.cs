using System;
using System.Text;
using System.Threading;

namespace FrozenRA;

internal static class DesktopOverlay
{
	internal sealed class Pixels : IDisposable
	{
		internal int Width;

		internal int Height;

		internal int Generation;

		internal byte[] Data;

		public void Dispose()
		{
			FrameBuffers.Return(Interlocked.Exchange(ref Data, null));
		}
	}

	private sealed record Request(AppearanceTheme Theme, int Generation, string Name, string Rating, string Delta, double Age, int Width, int Height, int Phase, bool GameFrame, SongTitleBadge Title, int TitlePhase, PackBackgroundBadge Background, int BackgroundPhase);

	internal sealed class Session
	{
		private readonly Func<IntPtr> _ownerSource;

		private readonly AutoResetEvent _signal = new AutoResetEvent(initialState: false);

		private readonly AutoResetEvent _windowWake = new AutoResetEvent(initialState: false);

		private readonly Thread _windowThread;

		private readonly Thread _rasterThread;

		private readonly object _requestGate = new object();

		private readonly NativeWindow.WindowCallback _callback;

		private readonly OverlayMotion _x = new OverlayMotion();

		private readonly OverlayMotion _y = new OverlayMotion();

		private readonly OverlayMotion _alpha = new OverlayMotion();

		private readonly OverlayMotion _hover = new OverlayMotion();

		private volatile bool _alive = true;

		private bool _shown;

		private bool _dormant;

		private Request _requested;

		private Request _lastRequested;

		private Request _baseRequest;

		private IntPtr _baseImage;

		private IntPtr _foregroundImage;

		private AppearanceRenderer.SongTitlePlacement _baseTitle;

		private Pixels _ready;

		private NativeWindow.Surface _surface;

		private IntPtr _window;

		private IntPtr _owner;

		private int _paintedGeneration = -1;

		private long _nextOwnerLookup;

		internal long RenderedFrames;

		internal long PresentedFrames;

		internal long DiscardedFrames;

		internal long ActiveWorkTicks;

		internal readonly object SurfaceGate = new object();

		internal string LastError { get; private set; }

		internal IntPtr Window => _window;

		internal int PaintedGeneration => Volatile.Read(ref _paintedGeneration);

		internal (int Width, int Height) SurfaceSize
		{
			get
			{
				lock (SurfaceGate)
				{
					return (Width: _surface?.Width ?? 0, Height: _surface?.Height ?? 0);
				}
			}
		}

		internal byte[] CopySurface()
		{
			lock (SurfaceGate)
			{
				return _surface?.CopyPixels() ?? Array.Empty<byte>();
			}
		}

		internal Session(Func<IntPtr> owner)
		{
			_ownerSource = owner;
			_callback = WindowMessage;
			_windowThread = new Thread(WindowLoop)
			{
				IsBackground = true,
				Name = "FrozenRA window"
			};
			_rasterThread = new Thread(RasterLoop)
			{
				IsBackground = true,
				Name = "FrozenRA raster"
			};
		}

		internal void Start()
		{
			PresentationState.Changed += Wake;
			_rasterThread.Start();
			_windowThread.Start();
		}

		private void Wake()
		{
			try
			{
				_windowWake.Set();
			}
			catch (ObjectDisposedException)
			{
			}
		}

		internal void Stop()
		{
			_alive = false;
			Wake();
			try
			{
				_signal.Set();
			}
			catch (ObjectDisposedException)
			{
			}
			if (Thread.CurrentThread != _windowThread)
			{
				_windowThread.Join(3000);
			}
		}

		private IntPtr WindowMessage(IntPtr window, uint message, IntPtr w, IntPtr l)
		{
			switch (message)
			{
			case 16u:
				_alive = false;
				return IntPtr.Zero;
			case 132u:
				return new IntPtr(-1);
			case 33u:
				return new IntPtr(3);
			default:
				return NativeWindow.DefWindowProcW(window, message, w, l);
			}
		}

		private void WindowLoop()
		{
			string text = "FrozenRA.Surface." + Environment.ProcessId;
			try
			{
				_window = NativeWindow.Create(text, _callback);
				if (_window == IntPtr.Zero)
				{
					throw new InvalidOperationException("PTT 窗口创建失败");
				}
				while (_alive)
				{
					NativeWindow.Message message;
					while (NativeWindow.PeekMessageW(out message, IntPtr.Zero, 0u, 0u, 1u))
					{
						NativeWindow.TranslateMessage(ref message);
						NativeWindow.DispatchMessageW(ref message);
					}
					try
					{
						Tick();
					}
					catch (Exception ex)
					{
						LastError = ex.Message;
						Plugin.Logger.LogWarning((object)("[Overlay] " + ex.Message));
						Thread.Sleep(250);
					}
					_windowWake.WaitOne(PresentationState.Gameplay ? 250 : 8);
				}
			}
			catch (Exception ex2)
			{
				LastError = ex2.ToString();
				Plugin.Logger.LogError((object)("[Overlay] " + ex2.Message));
			}
			finally
			{
				_alive = false;
				_signal.Set();
				bool flag = _rasterThread.Join(2000);
				PresentationState.Changed -= Wake;
				_windowWake.Dispose();
				Interlocked.Exchange(ref _ready, null)?.Dispose();
				lock (SurfaceGate)
				{
					_surface?.Dispose();
					_surface = null;
				}
				GameOverlayBridge.Reset();
				GameOverlayBridge.SetPose(default);
				if (_window != IntPtr.Zero)
				{
					NativeWindow.DestroyWindow(_window);
				}
				_window = IntPtr.Zero;
				NativeWindow.UnregisterClassW(text, NativeWindow.GetModuleHandleW(null));
				if (flag)
				{
					_signal.Dispose();
				}
			}
		}

		private void Tick()
		{
			if (PresentationState.Gameplay)
			{
				if (!_dormant)
				{
					_dormant = true;
					SetVisible(value: false);
					GameOverlayBridge.Reset();
					GameOverlayBridge.SetPose(default);
					lock (_requestGate)
					{
						_requested = null;
					}
					Interlocked.Exchange(ref _ready, null)?.Dispose();
					_lastRequested = null;
					_alpha.Snap(0.0, (double)Environment.TickCount64 / 1000.0);
				}
				return;
			}
			_dormant = false;
			ActiveWorkTicks++;
			long tickCount = Environment.TickCount64;
			if ((_owner == IntPtr.Zero || !NativeWindow.IsWindow(_owner)) && tickCount >= _nextOwnerLookup)
			{
				_nextOwnerLookup = tickCount + 500;
				_owner = _ownerSource();
				if (_owner != IntPtr.Zero)
				{
					NativeWindow.SetWindowLongPtrW(_window, -8, _owner);
				}
			}
			if (_owner == IntPtr.Zero || !NativeWindow.GetClientRect(_owner, out var rect))
			{
				SetVisible(value: false);
				GameOverlayBridge.SetPose(default);
				return;
			}
			NativeWindow.Point point = default;
			NativeWindow.ClientToScreen(_owner, ref point);
			(AppearanceTheme, int) tuple = AppearanceStore.Snapshot();
			AppearanceTheme item = tuple.Item1;
			AppearanceCanvas appearanceCanvas = item.State.Canvas["overlay"];
			(int, int) tuple2 = AppearanceRenderer.OverlayDimensions(item);
			double now = (double)tickCount / 1000.0;
			bool flag = PresentationState.ShowOverlay && !Plugin.OverlayManuallyHidden && !NativeWindow.IsIconic(_owner);
			(int, int) tuple3 = OverlayGeometry.Locate(appearanceCanvas.Anchor, tuple2.Item1, tuple2.Item2, rect.Right, rect.Bottom, appearanceCanvas.ScreenX, appearanceCanvas.ScreenY);
			int num = (int)Math.Round(_x.MoveTo(tuple3.Item1, now, 0.14));
			int num2 = (int)Math.Round(_y.MoveTo(flag ? tuple3.Item2 : (-tuple2.Item2 - 40), now, 0.18));
			float num3 = (float)_alpha.MoveTo(flag ? 1 : 0, now, 0.16);
			double num4 = (NativeWindow.GetCursorPos(out var point2) ? OverlayGeometry.CursorOpacity(point2.X, point2.Y, point.X + num, point.Y + num2, tuple2.Item1, tuple2.Item2) : 1.0);
			num3 *= (float)_hover.MoveTo(num4, now, (num4 < 0.5) ? 0.12 : 0.25);
			GameOverlayBridge.SetPose(new GameOverlayBridge.Pose
			{
				X = num,
				Y = num2,
				Width = tuple2.Item1,
				Height = tuple2.Item2,
				ClientWidth = rect.Right,
				ClientHeight = rect.Bottom,
				Alpha = num3
			});
			double age = 0.0;
			string text;
			string name;
			string text2;
			lock (Plugin.RatingDataGate)
			{
				text = RatingDeltaEffect.FormatRating(Plugin.PlayerRating);
				name = item.State.Name;
				text2 = (Plugin.HasRatingDelta ? Plugin.RatingDeltaText : "");
				if ((text2.Length > 0) & flag)
				{
					if (Plugin.RatingDeltaVisibleAt == DateTime.MinValue)
					{
						Plugin.RatingDeltaVisibleAt = DateTime.Now;
					}
					age = (DateTime.Now - Plugin.RatingDeltaVisibleAt).TotalSeconds;
				}
			}
			SongTitleBadge songTitleBadge = SongTitles.Equipped(item);
			PackBackgroundBadge packBackgroundBadge = PackBackgrounds.Equipped(item);
			AppearanceLayer appearanceLayer = item.State.Overlay["bg"];
			long num5 = tickCount * 30 / 1000;
			int num6 = (int)((flag && packBackgroundBadge.Animated && appearanceLayer.Visible && appearanceLayer.Opacity > 0.0) ? (num5 % 120) : 0);
			AppearanceLayer appearanceLayer2 = item.State.Overlay["name"];
			int num7 = (int)((flag && songTitleBadge.Tier.Length > 0 && appearanceLayer2.Visible && appearanceLayer2.Opacity > 0.0) ? (num5 % ((songTitleBadge.Tier == "gold") ? 75 : 90)) : 0);
			int num8 = ((text2.Length != 0) ? RatingDeltaEffect.Phase(age).Key : 0);
			bool wantsFrame = GameOverlayBridge.WantsFrame;
			Request lastRequested = _lastRequested;
			if (lastRequested == null || lastRequested.Generation != tuple.Item2 || lastRequested.Rating != text || lastRequested.Name != name || lastRequested.Delta != text2 || lastRequested.Phase != num8 || lastRequested.GameFrame != wantsFrame || lastRequested.Title != songTitleBadge || lastRequested.TitlePhase != num7 || lastRequested.Background != packBackgroundBadge || lastRequested.BackgroundPhase != num6)
			{
				Request request = new Request(item, tuple.Item2, name, text, text2, age, tuple2.Item1, tuple2.Item2, num8, wantsFrame, songTitleBadge, num7, packBackgroundBadge, num6);
				lock (_requestGate)
				{
					_requested = request;
				}
				_lastRequested = request;
				_signal.Set();
			}
			Pixels pixels = Interlocked.Exchange(ref _ready, null);
			if (pixels != null)
			{
				try
				{
					if (pixels.Generation >= Volatile.Read(ref _paintedGeneration))
					{
						lock (SurfaceGate)
						{
							if (_surface == null || _surface.Width != pixels.Width || _surface.Height != pixels.Height)
							{
								_surface?.Dispose();
								_surface = new NativeWindow.Surface(pixels.Width, pixels.Height);
							}
							_surface.CopyFrom(pixels.Data);
							Volatile.Write(ref _paintedGeneration, pixels.Generation);
							PresentedFrames++;
						}
					}
					else
					{
						DiscardedFrames++;
					}
				}
				finally
				{
					pixels.Dispose();
				}
			}
			lock (SurfaceGate)
			{
				if (_surface != null)
				{
					byte b = GameOverlayBridge.WindowAlpha(num3);
					_surface.Present(_window, point.X + num, point.Y + num2, b);
					SetVisible(b != 0);
				}
			}
		}

		private void SetVisible(bool value)
		{
			if (_shown != value)
			{
				NativeWindow.ShowWindow(_window, value ? 4 : 0);
				_shown = value;
			}
		}

		internal bool IsShown => _shown;

		private void RasterLoop()
		{
			try
			{
				while (_alive)
				{
					_signal.WaitOne();
					if (!_alive)
					{
						break;
					}
					Request requested;
					lock (_requestGate)
					{
						requested = _requested;
						_requested = null;
					}
					if (requested == null)
					{
						continue;
					}
					if (PresentationState.Gameplay)
					{
						DiscardedFrames++;
						continue;
					}
					try
					{
						Pixels pixels = Render(requested);
						if (_alive && !PresentationState.Gameplay)
						{
							Interlocked.Exchange(ref _ready, pixels)?.Dispose();
						}
						else
						{
							pixels.Dispose();
							DiscardedFrames++;
						}
						RenderedFrames++;
					}
					catch (Exception ex)
					{
						LastError = ex.Message;
						Plugin.Logger.LogWarning((object)("[Overlay] 绘图失败：" + ex.Message));
						_lastRequested = null;
					}
				}
			}
			finally
			{
				if (_baseImage != IntPtr.Zero)
				{
					AppearanceRenderer.DisposeBitmap(_baseImage);
				}
				_baseImage = IntPtr.Zero;
				if (_foregroundImage != IntPtr.Zero)
				{
					AppearanceRenderer.DisposeBitmap(_foregroundImage);
				}
				_foregroundImage = IntPtr.Zero;
				_baseRequest = null;
			}
		}

		private unsafe Pixels Render(Request request)
		{
			Request baseRequest = _baseRequest;
			if (_baseImage == IntPtr.Zero || baseRequest.Generation != request.Generation || baseRequest.Name != request.Name || baseRequest.Rating != request.Rating || baseRequest.Width != request.Width || baseRequest.Height != request.Height || baseRequest.Title != request.Title || baseRequest.Background != request.Background)
			{
				bool animated = request.Background.Animated;
				IntPtr intPtr = IntPtr.Zero;
				IntPtr intPtr2 = IntPtr.Zero;
				try
				{
					intPtr = AppearanceRenderer.OverlayBaseFrame(request.Theme, request.Name, request.Rating, "", request.Width, request.Height, 1.0, request.Title, out _baseTitle, request.Background, animated ? 1 : 0);
					if (animated)
					{
						intPtr2 = AppearanceRenderer.OverlayBaseFrame(request.Theme, request.Name, request.Rating, "", request.Width, request.Height, 1.0, request.Title, out _baseTitle, request.Background, 2);
					}
				}
				catch
				{
					if (intPtr != IntPtr.Zero)
					{
						AppearanceRenderer.DisposeBitmap(intPtr);
					}
					if (intPtr2 != IntPtr.Zero)
					{
						AppearanceRenderer.DisposeBitmap(intPtr2);
					}
					throw;
				}
				if (_baseImage != IntPtr.Zero)
				{
					AppearanceRenderer.DisposeBitmap(_baseImage);
				}
				if (_foregroundImage != IntPtr.Zero)
				{
					AppearanceRenderer.DisposeBitmap(_foregroundImage);
				}
				_baseImage = intPtr;
				_foregroundImage = intPtr2;
				_baseRequest = request;
			}
			IntPtr image = AppearanceRenderer.OverlayDeltaFrame(_baseImage, request.Theme, request.Width, request.Height, request.Delta, request.Age, _baseTitle, (double)request.TitlePhase / 30.0, request.Background, _foregroundImage, (double)request.BackgroundPhase / 30.0);
			NativeWindow.Rect rect = new NativeWindow.Rect
			{
				Right = request.Width,
				Bottom = request.Height
			};
			Pixels pixels = new Pixels
			{
				Width = request.Width,
				Height = request.Height,
				Generation = request.Generation
			};
			try
			{
				int num = NativeWindow.GdipBitmapLockBits(image, ref rect, 1, 2498570, out var data);
				if (num != 0)
				{
					throw new InvalidOperationException("Bitmap lock: " + num);
				}
				try
				{
					GameOverlayBridge.PublishBitmap(data.Scan0, data.Stride, request.Width, request.Height, request.Generation, allowIntermediate: true);
					pixels.Data = FrameBuffers.Rent(checked(request.Width * request.Height * 4));
					fixed (byte* data2 = pixels.Data)
					{
						for (int i = 0; i < request.Height; i++)
						{
							byte* ptr = (byte*)(void*)data.Scan0 + i * data.Stride;
							byte* ptr2 = data2 + i * request.Width * 4;
							int num2 = 0;
							while (num2 < request.Width)
							{
								int num3 = ptr[3];
								*ptr2 = (byte)(*ptr * num3 / 255);
								ptr2[1] = (byte)(ptr[1] * num3 / 255);
								ptr2[2] = (byte)(ptr[2] * num3 / 255);
								ptr2[3] = (byte)num3;
								num2++;
								ptr += 4;
								ptr2 += 4;
							}
						}
					}
					return pixels;
				}
				finally
				{
					NativeWindow.GdipBitmapUnlockBits(image, ref data);
				}
			}
			catch
			{
				pixels.Dispose();
				throw;
			}
			finally
			{
				AppearanceRenderer.DisposeBitmap(image);
			}
		}
	}

	private static readonly object Gate = new object();

	private static Session _session;

	internal static Session Active
	{
		get
		{
			lock (Gate)
			{
				return _session;
			}
		}
	}

	internal static bool IsVisible
	{
		get
		{
			lock (Gate)
			{
				return (_session?.IsShown ?? false) && !Plugin.OverlayManuallyHidden && PresentationState.ShowOverlay && !PresentationState.Gameplay;
			}
		}
	}

	internal static void Start(Func<IntPtr> owner = null)
	{
		lock (Gate)
		{
			if (_session == null)
			{
				_session = new Session(owner ?? new Func<IntPtr>(FindOwner));
				_session.Start();
			}
		}
	}

	internal static void Stop()
	{
		Session session;
		lock (Gate)
		{
			session = _session;
			_session = null;
		}
		session?.Stop();
	}

	private static IntPtr FindOwner()
	{
		IntPtr found = IntPtr.Zero;
		NativeWindow.EnumWindows((IntPtr window, IntPtr _) =>
		{
			NativeWindow.GetWindowThreadProcessId(window, out var process);
			if (process != (uint)Environment.ProcessId)
			{
				return true;
			}
			StringBuilder stringBuilder = new StringBuilder(64);
			NativeWindow.GetClassNameW(window, stringBuilder, stringBuilder.Capacity);
			if (stringBuilder.ToString() != "UnityWndClass")
			{
				return true;
			}
			found = window;
			return false;
		}, IntPtr.Zero);
		return found;
	}
}
