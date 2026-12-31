using System.Collections.Generic;

namespace FrozenRA;

public sealed class CompletionView
{
	public string Level { get; set; }

	public string PackId { get; set; }

	public string Difficulty { get; set; } = "all";

	public string PackName { get; set; }

	public string PackArtwork { get; set; }

	public string Language { get; set; }

	public string Title { get; set; }

	public string PlayerName { get; set; }

	public string RatingDisplay { get; set; }

	public CompletionCounts Counts { get; set; }

	public CompletionMedal Medal { get; set; }

	public List<CompletionLevel> Levels { get; set; }

	public List<CompletionPack> Packs { get; set; }

	public List<CompletionChart> Charts { get; set; }
}
