using System;
using System.Collections.Generic;
using System.IO;

namespace FrozenRA;

public readonly struct HotkeyBinding
{
	public readonly string Name;

	public readonly int Key;

	public readonly int Modifiers;

	private static readonly Dictionary<string, int> Keys = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
	{
		["Space"] = 32,
		["Enter"] = 13,
		["Tab"] = 9,
		["Backspace"] = 8,
		["Escape"] = 27,
		["Home"] = 36,
		["End"] = 35,
		["Insert"] = 45,
		["Delete"] = 46,
		["PageUp"] = 33,
		["PageDown"] = 34,
		["ArrowLeft"] = 37,
		["ArrowUp"] = 38,
		["ArrowRight"] = 39,
		["ArrowDown"] = 40,
		["Semicolon"] = 186,
		["Equal"] = 187,
		["Comma"] = 188,
		["Minus"] = 189,
		["Period"] = 190,
		["Slash"] = 191,
		["Backquote"] = 192,
		["BracketLeft"] = 219,
		["Backslash"] = 220,
		["BracketRight"] = 221,
		["Quote"] = 222,
		["NumpadMultiply"] = 106,
		["NumpadAdd"] = 107,
		["NumpadSubtract"] = 109,
		["NumpadDecimal"] = 110,
		["NumpadDivide"] = 111
	};

	private HotkeyBinding(string name, int key, int modifiers)
	{
		Name = name;
		Key = key;
		Modifiers = modifiers;
	}

	public static HotkeyBinding Parse(string value)
	{
		if (string.IsNullOrWhiteSpace(value) || value.Length > 64)
		{
			throw new InvalidDataException("请选择有效的快捷键");
		}
		string text = null;
		int num = 0;
		string[] array = value.Split('+');
		for (int i = 0; i < array.Length; i++)
		{
			string text2 = array[i].Trim();
			int num2 = (text2.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ? 1 : (text2.Equals("Alt", StringComparison.OrdinalIgnoreCase) ? 2 : (text2.Equals("Shift", StringComparison.OrdinalIgnoreCase) ? 4 : 0)));
			if (num2 != 0)
			{
				if ((num & num2) != 0)
				{
					throw new InvalidDataException("修饰键重复");
				}
				num |= num2;
			}
			else
			{
				if (text != null)
				{
					throw new InvalidDataException("每个功能只能绑定一个主键");
				}
				text = text2;
			}
		}
		if (text == null)
		{
			throw new InvalidDataException("请同时按下一个主键");
		}
		int value2;
		if (text.Length == 1)
		{
			char c = char.ToUpperInvariant(text[0]);
			if (c >= 'A' && c <= 'Z')
			{
				text = text.ToUpperInvariant();
				value2 = text[0];
				goto IL_0226;
			}
		}
		if (text.Length == 1)
		{
			char c = text[0];
			if (c >= '0' && c <= '9')
			{
				value2 = text[0];
				goto IL_0226;
			}
		}
		if (text.StartsWith("F", StringComparison.OrdinalIgnoreCase))
		{
			string text3 = text;
			if (int.TryParse(text3.Substring(1, text3.Length - 1), out var result) && result >= 1 && result <= 24)
			{
				text = "F" + result;
				value2 = 111 + result;
				goto IL_0226;
			}
		}
		if (text.StartsWith("Numpad", StringComparison.OrdinalIgnoreCase) && text.Length == 7)
		{
			char c = text[6];
			if (c >= '0' && c <= '9')
			{
				text = "Numpad" + text[6];
				value2 = 96 + text[6] - 48;
				goto IL_0226;
			}
		}
		if (Keys.TryGetValue(text, out value2))
		{
			foreach (KeyValuePair<string, int> key in Keys)
			{
				if (key.Value == value2)
				{
					text = key.Key;
					break;
				}
			}
			goto IL_0226;
		}
		throw new InvalidDataException("不支持这个按键，请使用字母、数字、功能键或常用按键");
		IL_0226:
		if (((num & 2) != 0 && (text == "F4" || text == "Tab")) || ((num & 1) != 0 && text == "Escape") || ((num & 3) == 3 && text == "Delete"))
		{
			throw new InvalidDataException("此组合键由系统保留，请选择其他按键");
		}
		return new HotkeyBinding((((num & 1) != 0) ? "Ctrl+" : "") + (((num & 2) != 0) ? "Alt+" : "") + (((num & 4) != 0) ? "Shift+" : "") + text, value2, num);
	}

	public static void Validate(HotkeySettings settings)
	{
		HotkeyBinding hotkeyBinding = Parse(settings.Editor);
		HotkeyBinding hotkeyBinding2 = Parse(settings.Overlay);
		HotkeyBinding hotkeyBinding3 = Parse(settings.Export);
		if (hotkeyBinding.Name == hotkeyBinding2.Name || hotkeyBinding.Name == hotkeyBinding3.Name || hotkeyBinding2.Name == hotkeyBinding3.Name)
		{
			throw new InvalidDataException("快捷键重复，请为三个功能选择不同的按键");
		}
		settings.Editor = hotkeyBinding.Name;
		settings.Overlay = hotkeyBinding2.Name;
		settings.Export = hotkeyBinding3.Name;
	}
}
