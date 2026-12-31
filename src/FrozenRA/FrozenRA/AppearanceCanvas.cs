namespace FrozenRA;

public sealed class AppearanceCanvas
{
	public int Width { get; set; }

	public int Height { get; set; }

	public int Columns { get; set; } = 5;

	public int Gap { get; set; } = 18;

	public string Anchor { get; set; } = "top-center";

	public int ScreenX { get; set; }

	public int ScreenY { get; set; } = 24;

	public double PanelScale { get; set; } = 100.0;

	public bool PreserveFontSize { get; set; } = true;

	public double TextScale { get; set; } = 100.0;

	public string OverlayStyle { get; set; } = "infalsus";

	public bool IncludeInGameScreenshots { get; set; }

	public string CardFont { get; set; } = "geometric";

	public string CardColor { get; set; } = "#F1EDF9";

	public double CardScale { get; set; } = 100.0;

	public bool JacketGrades { get; set; } = true;

	public bool JacketClearStates { get; set; } = true;

	public double JacketGlow { get; set; } = 70.0;

	public double HeaderHeight { get; set; } = 17.0;

	public string BackgroundStyle { get; set; } = "existing";

	public double ArtistScale { get; set; } = 125.0;

	public double DifficultyScale { get; set; } = 125.0;

	public double ScoreScale { get; set; } = 118.0;

	public string B30Style { get; set; } = "infalsus";

	public bool ShowOverflow { get; set; } = true;

	public bool ExportTimestamp { get; set; } = true;
}
