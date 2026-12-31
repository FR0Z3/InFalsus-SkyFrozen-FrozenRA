using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FrozenRA;

public static class PackagedDefaults
{
	private sealed class Seed
	{
		public string Fingerprint { get; set; }

		public Dictionary<string, string> Files { get; set; } = new Dictionary<string, string>();
	}

	private static string Hash(string file)
	{
		using FileStream inputStream = File.OpenRead(file);
		using SHA256 sHA = SHA256.Create();
		return Convert.ToHexString(sHA.ComputeHash(inputStream));
	}

	private static string Within(string root, string relative)
	{
		if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
		{
			throw new InvalidDataException("Invalid packaged resource path");
		}
		string fullPath = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
		if (!fullPath.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidDataException("Packaged resource is outside its directory");
		}
		return fullPath;
	}

	private static bool MergeMissing(string source, string target, string relative)
	{
		object obj;
		switch (relative)
		{
		default:
			obj = null;
			break;
		case "song-packs.json":
			obj = "packs";
			break;
		case "catalog.json":
		case "song-localization.json":
			obj = "songs";
			break;
		}
		string text = (string)obj;
		if (text == null && relative != "const.json")
		{
			return false;
		}
		JsonObject jsonObject;
		JsonObject jsonObject2;
		try
		{
			jsonObject = JsonNode.Parse(File.ReadAllText(target)) as JsonObject;
			jsonObject2 = JsonNode.Parse(File.ReadAllText(source)) as JsonObject;
		}
		catch (JsonException)
		{
			return false;
		}
		if (jsonObject == null || jsonObject2 == null)
		{
			return false;
		}
		int num = 0;
		if (text == null)
		{
			foreach (KeyValuePair<string, JsonNode> item in jsonObject2)
			{
				if (!jsonObject.ContainsKey(item.Key))
				{
					jsonObject.Add(item.Key, (item.Value == null) ? null : JsonNode.Parse(item.Value.ToJsonString()));
					num++;
				}
			}
		}
		else
		{
			if (!(jsonObject[text] is JsonArray jsonArray) || !(jsonObject2[text] is JsonArray jsonArray2))
			{
				return false;
			}
			HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
			foreach (JsonNode item2 in jsonArray)
			{
				if (!(item2 is JsonObject jsonObject3) || jsonObject3["id"] == null)
				{
					return false;
				}
				if (!hashSet.Add(jsonObject3["id"].ToString()))
				{
					return false;
				}
			}
			foreach (JsonNode item3 in jsonArray2)
			{
				if (!(item3 is JsonObject jsonObject4) || jsonObject4["id"] == null)
				{
					return false;
				}
				if (hashSet.Add(jsonObject4["id"].ToString()))
				{
					jsonArray.Add(JsonNode.Parse(item3.ToJsonString()));
					num++;
				}
			}
		}
		if (num == 0)
		{
			return false;
		}
		string text2 = target + ".package-update";
		File.WriteAllText(text2, jsonObject.ToJsonString(new JsonSerializerOptions
		{
			WriteIndented = true
		}));
		File.Move(text2, target, overwrite: true);
		return true;
	}

	public static string Apply(string configDirectory, string pluginDirectory)
	{
		string fullPath = Path.GetFullPath(Path.Combine(pluginDirectory, "Defaults"));
		string text = Path.Combine(fullPath, "seed.json");
		if (!File.Exists(text))
		{
			return null;
		}
		string fullPath2 = Path.GetFullPath(configDirectory);
		string text2 = Path.Combine(fullPath2, ".package-defaults.json");
		string text3 = Hash(text);
		Seed seed = null;
		if (File.Exists(text2))
		{
			try
			{
				seed = JsonSerializer.Deserialize<Seed>(File.ReadAllText(text2));
			}
			catch (JsonException)
			{
			}
		}
		if (seed?.Fingerprint == text3)
		{
			return null;
		}
		Seed seed2 = JsonSerializer.Deserialize<Seed>(File.ReadAllText(text)) ?? throw new InvalidDataException("Missing package resource manifest");
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (KeyValuePair<string, string> file in seed2.Files)
		{
			string path = Within(fullPath, file.Key);
			string item = Within(fullPath2, file.Key);
			if (!hashSet.Add(item) || !File.Exists(path) || file.Value == null || file.Value.Length != 64)
			{
				throw new InvalidDataException("Invalid or missing packaged resource: " + file.Key);
			}
		}
		int num = 0;
		int num2 = 0;
		int num3 = 0;
		foreach (KeyValuePair<string, string> file2 in seed2.Files)
		{
			string text4 = Within(fullPath2, file2.Key);
			bool flag = File.Exists(text4);
			if (flag)
			{
				if (seed?.Files == null || !seed.Files.TryGetValue(file2.Key, out var value))
				{
					if (MergeMissing(Within(fullPath, file2.Key), text4, file2.Key))
					{
						num2++;
					}
					else
					{
						num3++;
					}
					continue;
				}
				if (string.Equals(value, file2.Value, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				if (!string.Equals(Hash(text4), value, StringComparison.OrdinalIgnoreCase))
				{
					if (MergeMissing(Within(fullPath, file2.Key), text4, file2.Key))
					{
						num2++;
					}
					else
					{
						num3++;
					}
					continue;
				}
			}
			Directory.CreateDirectory(Path.GetDirectoryName(text4));
			string text5 = text4 + ".package-update";
			File.Copy(Within(fullPath, file2.Key), text5, overwrite: true);
			File.Move(text5, text4, overwrite: true);
			if (flag)
			{
				num2++;
			}
			else
			{
				num++;
			}
		}
		Directory.CreateDirectory(fullPath2);
		seed2.Fingerprint = text3;
		string text6 = text2 + ".tmp";
		File.WriteAllText(text6, JsonSerializer.Serialize(seed2));
		File.Move(text6, text2, overwrite: true);
		return "[Package] 默认资源：新增 " + num + "，更新 " + num2 + "，保留已有文件 " + num3;
	}
}
