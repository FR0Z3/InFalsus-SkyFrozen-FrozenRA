using System.Text.Json.Serialization;

namespace FrozenRA;

public readonly record struct PlayJudgements(int BigE, int EarlyE, int LateE, int EarlyNear, int LateNear, int Break, int Unjudged)
{
	[JsonIgnore]
	public int Errors => EarlyE + LateE + EarlyNear + LateNear + Break;

	[JsonIgnore]
	public int Total => BigE + EarlyE + LateE + EarlyNear + LateNear + Break + Unjudged;

	public static PlayJudgements operator +(PlayJudgements a, PlayJudgements b)
	{
		return new PlayJudgements(a.BigE + b.BigE, a.EarlyE + b.EarlyE, a.LateE + b.LateE, a.EarlyNear + b.EarlyNear, a.LateNear + b.LateNear, a.Break + b.Break, a.Unjudged + b.Unjudged);
	}
}
