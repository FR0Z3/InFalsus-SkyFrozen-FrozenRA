using System.Collections.Generic;

namespace FrozenRA;

public sealed class AppearanceTheme
{
	public string PackBackgroundId { get; set; } = "";

	public string PackBackgroundTier { get; set; } = "static";

	public string PackBackgroundVariant { get; set; } = "base";

	public string SongTitleId { get; set; } = "";

	public string SongTitleTier { get; set; } = "gold";

	public int Version { get; set; } = 1;

	public string Preset { get; set; } = "poster";

	public string ExportDirectory { get; set; } = "";

	public string InterfaceLanguage { get; set; } = "zh";

	public HotkeySettings Hotkeys { get; set; } = new HotkeySettings();

	public AppearanceState State { get; set; } = new AppearanceState();

	public Dictionary<string, AppearanceResource> Images { get; set; } = new Dictionary<string, AppearanceResource>();

	public Dictionary<string, AppearanceResource> Fonts { get; set; } = new Dictionary<string, AppearanceResource>();
}
