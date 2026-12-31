using System;

namespace FrozenRA;

public sealed class HotkeyTracker
{
	private string _editor;

	private string _overlay;

	private string _export;

	private HotkeyBinding _e;

	private HotkeyBinding _o;

	private HotkeyBinding _x;

	private int _previous;

	private bool _focused;

	public int Update(HotkeySettings settings, bool focused, Func<int, bool> down)
	{
		bool flag = settings.Editor != _editor || settings.Overlay != _overlay || settings.Export != _export;
		if (flag)
		{
			_e = HotkeyBinding.Parse(settings.Editor);
			_o = HotkeyBinding.Parse(settings.Overlay);
			_x = HotkeyBinding.Parse(settings.Export);
			_editor = settings.Editor;
			_overlay = settings.Overlay;
			_export = settings.Export;
		}
		bool flag2 = down(_e.Key);
		bool flag3 = down(_o.Key);
		bool flag4 = down(_x.Key);
		if (!flag2 && !flag3 && !flag4)
		{
			_previous = 0;
			_focused = focused;
			return 0;
		}
		int num = (int)((down(17) ? 1u : 0u) | (uint)(down(18) ? 2 : 0)) | (down(16) ? 4 : 0);
		int num2 = ((!down(91) && !down(92)) ? ((((num == _e.Modifiers) & flag2) ? 1 : 0) | (((num == _o.Modifiers) & flag3) ? 2 : 0) | (((num == _x.Modifiers) & flag4) ? 4 : 0)) : 0);
		int result = ((focused && _focused && !flag) ? (num2 & ~_previous) : 0);
		_previous = num2;
		_focused = focused;
		return result;
	}
}
