using System.Collections.Generic;

namespace FrozenRA;

public sealed class AppearanceB30Layout
{
	public Dictionary<string, AppearanceLayer> Layers { get; set; } = new Dictionary<string, AppearanceLayer>();

	public AppearanceCanvas Canvas { get; set; } = new AppearanceCanvas();
}
