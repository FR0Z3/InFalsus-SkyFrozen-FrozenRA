namespace FrozenRA;

public sealed record SongTitleBadge(string SongId, string Text, string Tier)
{
	public static readonly SongTitleBadge None = new SongTitleBadge("", "", "");
}
