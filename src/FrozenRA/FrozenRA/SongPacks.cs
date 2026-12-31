using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FrozenRA;

public static class SongPacks
{
	private sealed class Data
	{
		public List<SongPack> Packs { get; set; } = new List<SongPack>();
	}

	private static readonly object Gate = new object();

	private static string _root;

	private static long _stamp;

	private static long _length;

	private static List<SongPack> _packs;

	public static List<SongPack> All()
	{
		lock (Gate)
		{
			if (RuntimeGameData.Loaded)
			{
				string runtimeSignature = RuntimeGameData.Signature;
				if (_packs != null && _root == runtimeSignature)
				{
					return _packs;
				}
				_root = runtimeSignature;
				return _packs = RuntimeGameData.Packs();
			}
			string root = AppearanceStore.Root;
			FileInfo fileInfo = new FileInfo(Path.Combine(root, "song-packs.json"));
			if (_packs != null && _root == root && _stamp == (fileInfo.Exists ? fileInfo.LastWriteTimeUtc.Ticks : 0) && _length == (fileInfo.Exists ? fileInfo.Length : 0))
			{
				return _packs;
			}
			List<SongPack> packs = (fileInfo.Exists ? JsonSerializer.Deserialize<Data>(File.ReadAllText(fileInfo.FullName), AppearanceStore.JsonOptions) : new Data()).Packs;
			HashSet<string> hashSet = new HashSet<string>();
			foreach (SongPack item in packs)
			{
				if (string.IsNullOrEmpty(item.Id) || !hashSet.Add(item.Id))
				{
					throw new InvalidDataException("曲包资料包含重复编号");
				}
				AppearanceStore.SafePath(item.Artwork);
				if (!string.IsNullOrEmpty(item.CompletedArtwork))
				{
					AppearanceStore.SafePath(item.CompletedArtwork);
				}
				if (!string.IsNullOrEmpty(item.BackgroundArtwork))
				{
					AppearanceStore.SafePath(item.BackgroundArtwork);
				}
				PackArtworkFrame backgroundFrame = item.BackgroundFrame;
				if ((object)backgroundFrame == null || backgroundFrame.Valid)
				{
					PackArtworkFrame completedFrame = item.CompletedFrame;
					if ((object)completedFrame == null || completedFrame.Valid)
					{
						continue;
					}
				}
				throw new InvalidDataException("Invalid pack artwork framing");
			}
			_root = root;
			_stamp = (fileInfo.Exists ? fileInfo.LastWriteTimeUtc.Ticks : 0);
			_length = (fileInfo.Exists ? fileInfo.Length : 0);
			return _packs = packs;
		}
	}

	public static SongPack Find(string id)
	{
		if (string.IsNullOrEmpty(id) || id == "all")
		{
			return null;
		}
		return All().FirstOrDefault((SongPack p) => p.Id == id) ?? throw new InvalidDataException("找不到所选曲包，请重新选择");
	}
}
