using System;
using System.Threading;

namespace FrozenRA;

internal static class PresentationState
{
	private static int _bits;

	private static long _lastResultTick;

	private static readonly ManualResetEventSlim Idle = new ManualResetEventSlim(initialState: true);

	internal static bool Gameplay => (Volatile.Read(ref _bits) & 4) != 0;

	internal static bool AtResults => (Volatile.Read(ref _bits) & 1) != 0;

	internal static bool ShowOverlay => (Volatile.Read(ref _bits) & 2) != 0;

	internal static long Session { get; private set; }

	internal static event Action Changed;

	internal static void WaitForIdle()
	{
		while (Gameplay)
		{
			Idle.Wait();
		}
	}

	internal static void Shutdown()
	{
		Volatile.Write(ref _bits, 0);
		Idle.Set();
		Changed?.Invoke();
	}

	internal static void Observe(bool playing, bool results, bool selecting)
	{
		bool atResults = AtResults;
		long tickCount = Environment.TickCount64;
		if (results)
		{
			_lastResultTick = tickCount;
		}
		if (!atResults || results || playing || selecting || tickCount - _lastResultTick >= 750)
		{
			if (atResults && !results)
			{
				Plugin.ClearRatingDelta();
			}
			if (atResults != results)
			{
				Session++;
			}
			int num = (int)((results ? 1u : 0u) | (uint)((results || (selecting && !playing)) ? 2 : 0)) | ((playing && !results) ? 4 : 0);
			int num2 = Interlocked.Exchange(ref _bits, num);
			if ((num & 4) != 0)
			{
				Idle.Reset();
			}
			else
			{
				Idle.Set();
			}
			if (num2 != num)
			{
				Changed?.Invoke();
			}
		}
	}
}
