using System.Collections.Generic;
using System.Linq;

namespace FrozenRA;

public sealed class SongPack
{
	public string Id { get; set; }

	public string Slug { get; set; }

	public Dictionary<string, string> Names { get; set; } = new Dictionary<string, string>();

	public List<string> SongIds { get; set; } = new List<string>();

	public string Artwork { get; set; }

	public string CompletedArtwork { get; set; }

	public string BackgroundArtwork { get; set; }

	public PackArtworkFrame BackgroundFrame { get; set; }

	public PackArtworkFrame CompletedFrame { get; set; }

	public string Name(string language)
	{
		string text;
		if (!Names.TryGetValue(language, out var value))
		{
			text = Names.Values.FirstOrDefault();
			if (text == null)
			{
				return Id;
			}
		}
		else
		{
			text = value;
		}
		return text;
	}
}
