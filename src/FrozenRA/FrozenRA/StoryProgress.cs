using System;
using System.Collections.Generic;
using System.Threading;

namespace FrozenRA;

internal static class StoryProgress
{
	internal sealed class Snapshot
	{
		private readonly HashSet<string> _songs;

		private readonly HashSet<string> _completed;

		internal Snapshot(IEnumerable<string> songs, IEnumerable<string> completed)
		{
			_songs = new HashSet<string>(songs, StringComparer.Ordinal);
			_completed = new HashSet<string>(completed, StringComparer.Ordinal);
		}

		internal bool Known(string id)
		{
			return _songs.Contains(id);
		}

		internal bool Completed(string id)
		{
			return _completed.Contains(id);
		}

		internal bool Same(Snapshot other)
		{
			if (other != null && _songs.SetEquals(other._songs))
			{
				return _completed.SetEquals(other._completed);
			}
			return false;
		}
	}

	private static Snapshot _current;

	internal static Snapshot Current => Volatile.Read(ref _current);

	internal static bool Known(string id)
	{
		return Current?.Known(id) ?? false;
	}

	internal static void Reset()
	{
		Volatile.Write(ref _current, null);
	}

	internal static void Publish(IEnumerable<string> songs, IEnumerable<string> completed)
	{
		Snapshot snapshot = new Snapshot(songs, completed);
		if (!snapshot.Same(Current))
		{
			Volatile.Write(ref _current, snapshot);
		}
	}
}
