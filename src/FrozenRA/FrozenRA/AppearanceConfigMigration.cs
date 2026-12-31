using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace FrozenRA;

public static class AppearanceConfigMigration
{
	private sealed class PendingMigration
	{
		public int Version { get; set; } = 1;

		public string LegacyDirectory { get; set; }

		public string CanonicalThemeHash { get; set; }

		public bool Completed { get; set; }
	}

	private static string Hash(string file)
	{
		return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
	}

	public static void Apply()
	{
		string text = Path.Combine(AppearanceStore.Root, "appearance", "pending-editor-migration.json");
		if (!File.Exists(text))
		{
			return;
		}
		try
		{
			PendingMigration pendingMigration = JsonSerializer.Deserialize<PendingMigration>(File.ReadAllText(text), AppearanceStore.JsonOptions);
			if (pendingMigration == null || pendingMigration.Version != 1 || pendingMigration.Completed)
			{
				return;
			}
			string fullName = Directory.GetParent(AppearanceStore.Root).FullName;
			if (string.IsNullOrWhiteSpace(pendingMigration.LegacyDirectory) || Path.IsPathRooted(pendingMigration.LegacyDirectory))
			{
				throw new InvalidDataException("旧配置目录格式错误");
			}
			string fullPath = Path.GetFullPath(Path.Combine(fullName, pendingMigration.LegacyDirectory));
			if (!fullPath.StartsWith(fullName.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || string.Equals(fullPath, AppearanceStore.Root, StringComparison.OrdinalIgnoreCase))
			{
				throw new InvalidDataException("旧配置目录超出范围");
			}
			string text2 = Path.Combine(fullPath, "appearance", "theme.json");
			if (File.Exists(AppearanceStore.ThemePath) && File.Exists(text2) && string.Equals(Hash(AppearanceStore.ThemePath), pendingMigration.CanonicalThemeHash, StringComparison.OrdinalIgnoreCase) && !string.Equals(Hash(text2), pendingMigration.CanonicalThemeHash, StringComparison.OrdinalIgnoreCase))
			{
				AppearanceTheme appearanceTheme = JsonSerializer.Deserialize<AppearanceTheme>(File.ReadAllText(AppearanceStore.ThemePath), AppearanceStore.JsonOptions);
				AppearanceTheme appearanceTheme2 = JsonSerializer.Deserialize<AppearanceTheme>(File.ReadAllText(text2), AppearanceStore.JsonOptions);
				appearanceTheme2.ExportDirectory = appearanceTheme.ExportDirectory;
				AppearanceStore.Validate(appearanceTheme2);
				List<AppearanceResource> list = new List<AppearanceResource>(appearanceTheme2.Images.Values);
				list.AddRange(appearanceTheme2.Fonts.Values);
				HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				foreach (AppearanceResource item in list)
				{
					string[] array = new string[2] { item.File, item.OriginalFile };
					foreach (string text3 in array)
					{
						if (!string.IsNullOrWhiteSpace(text3))
						{
							hashSet.Add(text3);
						}
					}
				}
				foreach (string item2 in hashSet)
				{
					string text4 = AppearanceStore.SafePath(item2);
					string fullPath2 = Path.GetFullPath(Path.Combine(fullPath, item2.Replace('/', Path.DirectorySeparatorChar)));
					if (!fullPath2.StartsWith(fullPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
					{
						throw new InvalidDataException("旧资源路径超出范围");
					}
					if (!File.Exists(text4))
					{
						if (!File.Exists(fullPath2))
						{
							throw new FileNotFoundException("旧外观资源不存在", fullPath2);
						}
						Directory.CreateDirectory(Path.GetDirectoryName(text4));
						File.Copy(fullPath2, text4);
					}
				}
				string text5 = Path.Combine(AppearanceStore.Root, "backups", DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss") + "-editor-migration");
				Directory.CreateDirectory(text5);
				File.Copy(AppearanceStore.ThemePath, Path.Combine(text5, "theme.json"), overwrite: true);
				AppearanceStore.Save(appearanceTheme2);
				Plugin.Logger.LogInfo((object)"[Appearance] 已迁移兼容面板中保存的外观设置");
			}
			pendingMigration.Completed = true;
			string text6 = text + ".tmp";
			File.WriteAllText(text6, JsonSerializer.Serialize(pendingMigration, AppearanceStore.JsonOptions));
			File.Move(text6, text, overwrite: true);
		}
		catch (Exception ex)
		{
			Plugin.Logger.LogWarning((object)("[Appearance] 兼容外观迁移未完成，保留现有设置：" + ex.Message));
		}
	}
}
