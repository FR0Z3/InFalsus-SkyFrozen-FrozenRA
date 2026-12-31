using System;

namespace FrozenRA;

public readonly struct RatingDeltaPhase(double opacity, double offset)
{
	public readonly double Opacity = opacity;

	public readonly double OffsetY = offset;

	public readonly int Key = (int)Math.Round(opacity * 255.0) + 256 * (int)Math.Round((offset + 6.0) * 4.0);
}
