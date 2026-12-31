using System.Collections.Generic;
using FrozenRA.Core;

namespace FrozenRA;

internal sealed class PlayHistoryLedger
{
	private readonly Dictionary<ChartId, HashSet<DetailedPlay>> _seen = new Dictionary<ChartId, HashSet<DetailedPlay>>();

	private readonly Dictionary<ChartId, PlayHistoryChart> _charts = new Dictionary<ChartId, PlayHistoryChart>();

	internal long Revision { get; private set; }

	internal void Observe(DetailedPlay play)
	{
		if (play == null || !play.Chart.IsValid || (play.Score == 0L && play.Timestamp == 0L && play.Judgements.Total == 0))
		{
			return;
		}
		if (!_seen.TryGetValue(play.Chart, out var value))
		{
			value = (_seen[play.Chart] = new HashSet<DetailedPlay>());
		}
		if (value.Add(play))
		{
			_charts.TryGetValue(play.Chart, out var value2);
			DetailedPlay detailedPlay = value2?.Best;
			if (IsBetter(play, detailedPlay))
			{
				detailedPlay = play;
			}
			_charts[play.Chart] = new PlayHistoryChart(new PlayHistoryNode(play, value2?.Head), (value2?.Count ?? 0) + 1, detailedPlay);
			Revision++;
		}
	}

	internal static bool IsBetter(DetailedPlay candidate, DetailedPlay old)
	{
		if (!(old == null) && candidate.Score <= old.Score)
		{
			if (candidate.Score == old.Score && candidate.Judgements.Total > 0 && old.Judgements.Total > 0)
			{
				return candidate.Judgements.Errors < old.Judgements.Errors;
			}
			return false;
		}
		return true;
	}

	internal Dictionary<ChartId, PlayHistoryChart> Snapshot()
	{
		return new Dictionary<ChartId, PlayHistoryChart>(_charts);
	}
}
