using System.Text.Json.Serialization;
using FrozenRA.Core;

namespace FrozenRA;

public sealed record DetailedPlay(string SongId, string Difficulty, ulong Score, int Dive, bool Clear, bool FullLink, bool PerfectDive, ulong Timestamp, int MaxCombo, PlayJudgements Tap, PlayJudgements Hold, PlayJudgements Sky, PlayJudgements Flick)
{
	[JsonIgnore]
	public ChartId Chart => new ChartId(SongId, Difficulty);

	[JsonIgnore]
	public PlayJudgements Judgements => Tap + Hold + Sky + Flick;
}
