namespace FrozenRA;

public sealed record PackArtworkFrame(double X, double Y, double Width, double Height, double FocusX, double FocusY, double Aspect)
{
	internal bool Valid
	{
		get
		{
			if (double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Width) && double.IsFinite(Height) && double.IsFinite(FocusX) && double.IsFinite(FocusY) && double.IsFinite(Aspect) && X >= 0.0 && Y >= 0.0 && Width > 0.0 && Height > 0.0 && X + Width <= 100.0 && Y + Height <= 100.0 && FocusX >= 0.0 && FocusX <= 100.0 && FocusY >= 0.0 && FocusY <= 100.0)
			{
				return Aspect > 0.0;
			}
			return false;
		}
	}
}
