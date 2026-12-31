namespace FrozenRA;

public sealed record PackBackgroundItem(string PackId, string Name, string Tier, string Artwork, int Total, ulong ScoreTotal, ulong MaxScore, int PerfectDive, double Required, bool Unlocked, string Variant);
