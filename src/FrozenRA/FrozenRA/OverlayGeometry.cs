using System;

namespace FrozenRA;

internal static class OverlayGeometry
{
	internal static (int X, int Y) Locate(string anchor, int width, int height, int clientWidth, int clientHeight, int offsetX, int offsetY)
	{
		int num;
		switch (anchor)
		{
		case "top-left":
		case "middle-left":
		case "bottom-left":
			num = 0;
			break;
		case "top-right":
		case "middle-right":
		case "bottom-right":
			num = 2;
			break;
		default:
			num = 1;
			break;
		}
		int num2 = num;
		switch (anchor)
		{
		case "middle-left":
		case "middle-center":
		case "middle-right":
			num = 1;
			break;
		case "bottom-left":
		case "bottom-center":
		case "bottom-right":
			num = 2;
			break;
		default:
			num = 0;
			break;
		}
		int num3 = num;
		return (X: (clientWidth - width) * num2 / 2 + offsetX, Y: (clientHeight - height) * num3 / 2 + offsetY);
	}

	internal static double CursorOpacity(int cursorX, int cursorY, int left, int top, int width, int height)
	{
		double num = cursorX - Math.Clamp(cursorX, left, left + width);
		double num2 = cursorY - Math.Clamp(cursorY, top, top + height);
		return Math.Clamp((Math.Sqrt(num * num + num2 * num2) - 20.0) / 60.0, 0.0, 1.0);
	}
}
