using System.Text.Json;

namespace FrozenRA;

public sealed class AppearanceResource
{
	public string Id { get; set; }

	public string File { get; set; }

	public string OriginalFile { get; set; }

	public string Name { get; set; }

	public JsonElement? Crop { get; set; }
}
