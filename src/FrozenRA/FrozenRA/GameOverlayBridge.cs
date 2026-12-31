using System;
using System.Threading;

namespace FrozenRA;

internal static class GameOverlayBridge
{
	internal sealed class Frame : IDisposable
	{
		public int Width;

		public int Height;

		public int Generation;

		public byte[] Rgba;

		internal bool AllowIntermediate;

		public void Dispose()
		{
			FrameBuffers.Return(Interlocked.Exchange(ref Rgba, null));
		}
	}

	internal struct Pose
	{
		public int X;

		public int Y;

		public int Width;

		public int Height;

		public int ClientWidth;

		public int ClientHeight;

		public float Alpha;

		public bool Map(int screenWidth, int screenHeight, out float x, out float y, out float width, out float height)
		{
			x = (y = (width = (height = 0f)));
			if (ClientWidth <= 0 || ClientHeight <= 0 || screenWidth <= 0 || screenHeight <= 0)
			{
				return false;
			}
			float num = (float)screenWidth / (float)ClientWidth;
			float num2 = (float)screenHeight / (float)ClientHeight;
			x = (float)X * num;
			y = (float)Y * num2;
			width = (float)Width * num;
			height = (float)Height * num2;
			if (width > 0f)
			{
				return height > 0f;
			}
			return false;
		}
	}

	private static readonly object Gate = new object();

	private static Frame _pending;

	private static Pose _pose;

	private static volatile bool _available;

	private static volatile bool _ready;

	private static int _displayedGeneration = -1;

	public static bool Enabled => AppearanceStore.Current.State.Canvas["overlay"].IncludeInGameScreenshots;

	public static bool WantsFrame
	{
		get
		{
			if (!PresentationState.Gameplay && Enabled)
			{
				return _available;
			}
			return false;
		}
	}

	public static bool UseGameRenderer
	{
		get
		{
			if (WantsFrame)
			{
				return _ready;
			}
			return false;
		}
	}

	public static void SetAvailable(bool value)
	{
		_available = value;
		if (!value)
		{
			Reset();
		}
	}

	public static void SetReady(bool value)
	{
		_ready = value;
	}

	public static byte WindowAlpha(float alpha)
	{
		return (byte)Math.Clamp((int)(alpha * 255f * (float)((!UseGameRenderer) ? 1 : 0)), 0, 255);
	}

	public static void SetPose(Pose pose)
	{
		lock (Gate)
		{
			_pose = pose;
		}
	}

	public static Pose GetPose()
	{
		lock (Gate)
		{
			return _pose;
		}
	}

	public static void Reset()
	{
		_ready = false;
		Volatile.Write(ref _displayedGeneration, -1);
		Interlocked.Exchange(ref _pending, null)?.Dispose();
	}

	public static Frame TakeFrame()
	{
		Frame frame = Interlocked.Exchange(ref _pending, null);
		if (frame != null && (!WantsFrame || frame.Generation < Volatile.Read(ref _displayedGeneration) || (!frame.AllowIntermediate && frame.Generation != AppearanceStore.Generation)))
		{
			frame.Dispose();
			return null;
		}
		if (frame != null)
		{
			Volatile.Write(ref _displayedGeneration, frame.Generation);
		}
		return frame;
	}

	public unsafe static void PublishBitmap(IntPtr scan0, int stride, int width, int height, int generation, bool allowIntermediate = false)
	{
		if (!WantsFrame || generation < Volatile.Read(ref _displayedGeneration) || (!allowIntermediate && generation != AppearanceStore.Generation))
		{
			return;
		}
		Frame frame = new Frame
		{
			Width = width,
			Height = height,
			Generation = generation,
			AllowIntermediate = allowIntermediate,
			Rgba = FrameBuffers.Rent(checked(width * height * 4))
		};
		try
		{
			fixed (byte* rgba = frame.Rgba)
			{
				for (int i = 0; i < height; i++)
				{
					byte* ptr = (byte*)(void*)scan0 + i * stride;
					byte* ptr2 = rgba + (height - 1 - i) * width * 4;
					for (int j = 0; j < width; j++)
					{
						*ptr2 = ptr[2];
						ptr2[1] = ptr[1];
						ptr2[2] = *ptr;
						ptr2[3] = ptr[3];
						ptr += 4;
						ptr2 += 4;
					}
				}
			}
			if (WantsFrame && generation >= Volatile.Read(ref _displayedGeneration) && (allowIntermediate || generation == AppearanceStore.Generation))
			{
				Interlocked.Exchange(ref _pending, frame)?.Dispose();
				frame = null;
			}
		}
		finally
		{
			frame?.Dispose();
		}
	}
}
