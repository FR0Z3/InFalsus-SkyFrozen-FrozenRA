namespace FrozenRA.Core;

public readonly record struct PlayRecord(ChartId Chart, ulong Score, int Dive, bool Clear, bool FullLink, bool PerfectDive);
