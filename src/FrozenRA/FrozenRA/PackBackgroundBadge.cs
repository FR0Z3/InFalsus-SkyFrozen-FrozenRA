namespace FrozenRA;

public sealed record PackBackgroundBadge(string PackId, string Name, string Tier, string Artwork, string Variant = "base", PackArtworkFrame Frame = null)
{
	public bool Animated
	{
		get
		{
			string tier = Tier;
			if (tier == "flow" || tier == "prism")
			{
				return true;
			}
			return false;
		}
	}

	public static readonly PackBackgroundBadge None = new PackBackgroundBadge("", "", "", "");
}
