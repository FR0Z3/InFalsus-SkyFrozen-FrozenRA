using System;
using System.Globalization;

namespace FrozenRA;

public static class RatingDeltaEffect
{
	public const double IntroDuration = 0.24;

	public const double BreathPeriod = 2.4;

	public const double DimOpacity = 0.0;

	public static string FormatRating(double rating)
	{
		return rating.ToString("F3", CultureInfo.InvariantCulture);
	}

	public static string FormatChange(double oldRating, double newRating)
	{
		if (!double.IsFinite(oldRating) || !double.IsFinite(newRating) || oldRating == newRating)
		{
			return "";
		}
		decimal num = decimal.Parse(FormatRating(oldRating), CultureInfo.InvariantCulture);
		decimal num2 = decimal.Parse(FormatRating(newRating), CultureInfo.InvariantCulture);
		return ((newRating >= oldRating) ? "+" : "−") + Math.Abs(num2 - num).ToString("F3", CultureInfo.InvariantCulture);
	}

	public static RatingDeltaPhase Phase(double age)
	{
		if (age < 0.0)
		{
			return new RatingDeltaPhase(0.0, 6.0);
		}
		if (age < 0.24)
		{
			double num = Ease(age / 0.24);
			return new RatingDeltaPhase(num, 6.0 * (1.0 - num));
		}
		double num2 = (age - 0.24) % 2.4;
		double num3 = (1.0 + Math.Cos(Math.PI * 2.0 * num2 / 2.4)) / 2.0;
		return new RatingDeltaPhase(0.0 + 1.0 * num3, 0.0);
		static double Ease(double t)
		{
			t = Math.Clamp(t, 0.0, 1.0);
			return t * t * (3.0 - 2.0 * t);
		}
	}
}
