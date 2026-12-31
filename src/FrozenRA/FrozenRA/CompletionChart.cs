using System.Text.Json.Serialization;

namespace FrozenRA;

public sealed class CompletionChart
{
	public string SongId { get; set; }

	public string Difficulty { get; set; }

	public string BaseName { get; set; }

	public string Title { get; set; }

	public string Artist { get; set; }

	public double Constant { get; set; }

	public bool Played { get; set; }

	public ulong? Score { get; set; }

	public int? Dive { get; set; }

	public double? Rating { get; set; }

	public bool IsClear { get; set; }

	public bool IsFC { get; set; }

	public bool IsPM { get; set; }

	public string Grade { get; set; }

	public string Status { get; set; }

	[JsonIgnore]
	public ChartRating Chart { get; set; }
}
