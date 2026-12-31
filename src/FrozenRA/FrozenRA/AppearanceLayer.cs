namespace FrozenRA;

public sealed class AppearanceLayer
{
	public double X { get; set; }

	public double Y { get; set; }

	public double Scale { get; set; } = 100.0;

	public double Opacity { get; set; } = 100.0;

	public bool Visible { get; set; } = true;

	public bool Mirror { get; set; }

	public string Font { get; set; } = "geometric";

	public string Color { get; set; } = "#F1EDF9";

	public double FontSize { get; set; }
}
