namespace FrozenRA.Core;

public readonly record struct ChartId(string SongId, string Difficulty)
{
	public string StorageKey => SongId + "|" + Difficulty;

	public bool IsValid
	{
		get
		{
			bool flag = !string.IsNullOrWhiteSpace(SongId);
			if (flag)
			{
				bool flag2;
				switch (Difficulty)
				{
				case "Minimal":
				case "Evolved":
				case "Ultimate":
				case "Forbidden":
					flag2 = true;
					break;
				default:
					flag2 = false;
					break;
				}
				flag = flag2;
			}
			return flag;
		}
	}
}
