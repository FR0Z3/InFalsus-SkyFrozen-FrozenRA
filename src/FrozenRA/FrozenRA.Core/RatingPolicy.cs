using System;
using System.Collections.Generic;
using System.Linq;

namespace FrozenRA.Core;

public static class RatingPolicy
{
	public static double Evaluate(double constant, ulong score, int dive)
	{
		if (!double.IsFinite(constant) || constant < 0.0)
		{
			throw new ArgumentOutOfRangeException("constant");
		}
		double num;
		if (score <= 90000000)
		{
			num = -2.0;
		}
		else if (score < 98000000)
		{
			num = ((double)score - 95000000.0) / 2500000.0;
		}
		else if (score < 99000000)
		{
			num = 1.2 + 0.4 * ((double)(score - 98000000) / 1000000.0);
		}
		else if (score < 100000000)
		{
			double num2 = (double)(score - 99000000) / 1000000.0;
			num = 1.6 + 0.3 * num2 * num2;
		}
		else
		{
			num = 1.9;
		}
		if (score >= 98000000)
		{
			num += 0.1;
		}
		if (score >= 99000000)
		{
			num += 0.8;
		}
		if (score >= 100000000)
		{
			num += 0.8;
		}
		double num3 = constant + num;
		if (dive >= 0)
		{
			return num3 + (double)dive / 100.0;
		}
		double num4 = 0.0 - (double)dive;
		double num5 = Math.Floor((0.0 - num4 * (num4 + 1.0) / 2.0) / 1.2);
		return num3 * Math.Max(0.1, 1.0 + num5 / 100.0);
	}

	public static RatingSummary Summarize(IEnumerable<double> ratings)
	{
		if (ratings == null)
		{
			throw new ArgumentNullException("ratings");
		}
		double[] array = (from value in ratings.Select((double value) =>
			{
				if (!double.IsFinite(value))
				{
					throw new ArgumentException("Rating must be finite", "ratings");
				}
				return value;
			})
			orderby value descending
			select value).Take(30).ToArray();
		if (array.Length == 0)
		{
			return new RatingSummary(0.0, 0.0, 0);
		}
		double num = 0.0;
		double num2 = 0.0;
		int num3 = 0;
		for (int num4 = 0; num4 < array.Length; num4++)
		{
			int num5 = ((num4 == 0) ? 4 : ((num4 >= 6) ? 1 : 2));
			num += array[num4] * (double)num5;
			num3 += num5;
			num2 += array[num4];
		}
		return new RatingSummary(num / (double)num3, num2 / (double)array.Length, array.Length);
	}
}
