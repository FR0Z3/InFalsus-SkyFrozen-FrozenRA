using System.Collections.Generic;

namespace FrozenRA;

public sealed class AppearanceState
{
	public bool B30Jackets { get; set; } = true;

	public int B30LayoutRevision { get; set; }

	public string Mode { get; set; } = "overlay";

	public string Selected { get; set; } = "art";

	public string Accent { get; set; } = "#8979DC";

	public bool Outline { get; set; }

	public string Art { get; set; } = "frozenra";

	public string Bg { get; set; } = "gradient";

	public string Name { get; set; } = "Player";

	public string TitleLanguage { get; set; } = "ja";

	public Dictionary<string, AppearanceB30Layout> B30Layouts { get; set; } = new Dictionary<string, AppearanceB30Layout>();

	public Dictionary<string, AppearanceLayer> Overlay { get; set; } = DefaultLayers(b30: false);

	public Dictionary<string, AppearanceLayer> B30 { get; set; } = DefaultLayers(b30: true);

	public Dictionary<string, string> ImageIds { get; set; } = new Dictionary<string, string>
	{
		["art"] = null,
		["bg"] = null
	};

	public Dictionary<string, AppearanceCanvas> Canvas { get; set; } = new Dictionary<string, AppearanceCanvas>
	{
		["overlay"] = new AppearanceCanvas
		{
			Width = 420,
			Height = 88
		},
		["b30"] = DefaultB30Canvas()
	};

	public static AppearanceCanvas DefaultB30Canvas()
	{
		return new AppearanceCanvas
		{
			Width = 1800,
			Height = 3240,
			Columns = 3,
			Gap = 44,
			HeaderHeight = 8.0,
			B30Style = "arc",
			BackgroundStyle = "infalsus",
			CardColor = "#F1F3FF"
		};
	}

	public static Dictionary<string, AppearanceLayer> DefaultLayers(bool b30)
	{
		return new Dictionary<string, AppearanceLayer>
		{
			["bg"] = new AppearanceLayer
			{
				X = 50.0,
				Y = 50.0
			},
			["art"] = new AppearanceLayer
			{
				X = (b30 ? 3 : 81),
				Y = (b30 ? 6 : 0)
			},
			["name"] = new AppearanceLayer
			{
				X = (b30 ? 18 : 4),
				Y = (b30 ? 17 : 9),
				FontSize = (b30 ? 72 : 24)
			},
			["rating"] = new AppearanceLayer
			{
				X = (b30 ? 68 : 44),
				Y = 9.0,
				FontSize = (b30 ? 48 : 38),
				Font = (b30 ? "geometric" : "oxanium")
			},
			["delta"] = new AppearanceLayer
			{
				X = (b30 ? 6 : 44),
				Y = (b30 ? 70 : 69),
				FontSize = ((!b30) ? 16 : 0),
				Color = "#9BFFD1",
				Visible = !b30,
				Font = "oxanium"
			}
		};
	}
}
