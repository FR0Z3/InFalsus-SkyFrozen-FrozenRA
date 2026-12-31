using System;
using System.Globalization;
using System.IO;

namespace FrozenRA;

public static class B30ExportFiles
{
	public static string DefaultDirectory
	{
		get
		{
			string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
			if (string.IsNullOrWhiteSpace(folderPath))
			{
				throw new DirectoryNotFoundException("无法找到当前用户的桌面文件夹");
			}
			return Path.Combine(folderPath, "InFalsusB30");
		}
	}

	public static string NormalizeDirectory(string directory)
	{
		if (string.IsNullOrWhiteSpace(directory))
		{
			return "";
		}
		directory = Environment.ExpandEnvironmentVariables(directory.Trim());
		if (!Path.IsPathFullyQualified(directory))
		{
			throw new InvalidDataException("请输入完整的文件夹路径，或点击浏览选择文件夹");
		}
		string fullPath = Path.GetFullPath(directory);
		if (File.Exists(fullPath))
		{
			throw new InvalidDataException("导出位置必须是文件夹，不能选择文件");
		}
		return fullPath;
	}

	public static string ResolveDirectory(string configuredDirectory)
	{
		string text = NormalizeDirectory(configuredDirectory);
		if (text.Length != 0)
		{
			return text;
		}
		return DefaultDirectory;
	}

	public static (string WithJackets, string WithoutJackets) CreatePaths(string directory)
	{
		int num = 1;
		string text2;
		string text3;
		while (true)
		{
			string text = ((num == 1) ? "" : ("_" + num.ToString(CultureInfo.InvariantCulture)));
			text2 = Path.Combine(directory, "b30" + text + ".png");
			text3 = Path.Combine(directory, "b30_nojacket" + text + ".png");
			if (!File.Exists(text2) && !File.Exists(text3))
			{
				break;
			}
			num++;
		}
		return (WithJackets: text2, WithoutJackets: text3);
	}

	public static string CreatePath(string directory, bool jackets)
	{
		string text = (jackets ? "b30" : "b30_nojacket");
		int num = 1;
		string text2;
		while (true)
		{
			text2 = Path.Combine(directory, text + ((num == 1) ? "" : ("_" + num.ToString(CultureInfo.InvariantCulture))) + ".png");
			if (!File.Exists(text2))
			{
				break;
			}
			num++;
		}
		return text2;
	}
}
