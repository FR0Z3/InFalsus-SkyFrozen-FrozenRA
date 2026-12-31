namespace FrozenRA.Core;

public sealed record ChartBest(ChartId Chart, ulong Score, int Dive, bool Clear, bool FullLink, bool PerfectDive);
