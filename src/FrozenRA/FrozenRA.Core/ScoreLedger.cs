using System;
using System.Collections.Generic;
using System.Linq;

namespace FrozenRA.Core;

public sealed class ScoreLedger
{
	private readonly Dictionary<ChartId, ChartBest> _best = new Dictionary<ChartId, ChartBest>();

	private long _revision;

	public int Count => _best.Count;

	public long Revision => _revision;

	public bool Observe(PlayRecord play)
	{
		if (!play.Chart.IsValid)
		{
			return false;
		}
		_best.TryGetValue(play.Chart, out var value);
		ulong num = ((value == null) ? play.Score : Math.Max(value.Score, play.Score));
		int num2 = ((value == null) ? play.Dive : Math.Max(value.Dive, play.Dive));
		bool flag = play.Clear || play.FullLink || play.PerfectDive || (value?.Clear ?? false);
		bool flag2 = play.FullLink || play.PerfectDive || (value?.FullLink ?? false);
		bool flag3 = play.PerfectDive || (value?.PerfectDive ?? false);
		if (value != null && num == value.Score && num2 == value.Dive && flag == value.Clear && flag2 == value.FullLink && flag3 == value.PerfectDive)
		{
			return false;
		}
		ChartBest value2 = new ChartBest(play.Chart, num, num2, flag, flag2, flag3);
		_best[play.Chart] = value2;
		_revision++;
		return true;
	}

	public ChartBest[] Snapshot()
	{
		return _best.Values.OrderBy((ChartBest best) => best.Chart.StorageKey, StringComparer.Ordinal).ToArray();
	}

	public RatedChart[] Rate(IReadOnlyDictionary<string, double> constants)
	{
		List<RatedChart> list = new List<RatedChart>(_best.Count);
		foreach (ChartBest value2 in _best.Values)
		{
			if (constants.TryGetValue(value2.Chart.StorageKey, out var value) && double.IsFinite(value) && !(value <= 0.0))
			{
				list.Add(new RatedChart(value2, value, RatingPolicy.Evaluate(value, value2.Score, value2.Dive)));
			}
		}
		return list.OrderByDescending((RatedChart chart) => chart.Rating).ThenBy((RatedChart chart) => chart.Best.Chart.StorageKey, StringComparer.Ordinal).ToArray();
	}
}
