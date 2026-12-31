namespace FrozenRA;

public static class ChartBadge
{
	public static string Grade(ulong score)
	{
		if (score < 99000000)
		{
			if (score < 98000000)
			{
				if (score < 95000000)
				{
					if (score < 90000000)
					{
						if (score < 85000000)
						{
							if (score < 80000000)
							{
								return "D";
							}
							return "C";
						}
						return "B";
					}
					return "A";
				}
				return "AA";
			}
			return "EX";
		}
		return "EX+";
	}

	public static string Clear(ChartRating chart)
	{
		if (!chart.IsPM)
		{
			if (!chart.IsFC)
			{
				return "";
			}
			return "FL";
		}
		return "PD";
	}

	public static string ClearColor(ChartRating chart)
	{
		if (!chart.IsPM)
		{
			return "#B699FF";
		}
		return "#FF8DD7";
	}

	public static string GradeColor(ulong score)
	{
		if (score < 99000000)
		{
			if (score < 98000000)
			{
				return "#D4E6F2";
			}
			return "#C3D5FF";
		}
		return "#FFE3AB";
	}

	public static string DifficultyColor(string difficulty)
	{
		return difficulty switch
		{
			"Minimal" => "#12BDFF", 
			"Evolved" => "#17DBE5", 
			"Ultimate" => "#9A7AE6", 
			"Forbidden" => "#FF4D5D", 
			_ => "#AAB4CD", 
		};
	}
}
