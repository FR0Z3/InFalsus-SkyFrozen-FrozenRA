using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace FrozenRA;

public static class ExportFolderPicker
{
	[ComImport]
	[Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellItem
	{
		void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IntPtr result);

		void GetParent(out IShellItem parent);

		void GetDisplayName(uint kind, out IntPtr name);

		void GetAttributes(uint mask, out uint attributes);

		void Compare(IShellItem other, uint hint, out int order);
	}

	[ComImport]
	[Guid("42F85136-DB7E-439C-85F1-E4075D135FC8")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IFileDialog
	{
		[PreserveSig]
		int Show(IntPtr owner);

		void SetFileTypes(uint count, IntPtr types);

		void SetFileTypeIndex(uint index);

		void GetFileTypeIndex(out uint index);

		void Advise(IntPtr events, out uint cookie);

		void Unadvise(uint cookie);

		void SetOptions(uint options);

		void GetOptions(out uint options);

		void SetDefaultFolder(IShellItem folder);

		void SetFolder(IShellItem folder);

		void GetFolder(out IShellItem folder);

		void GetCurrentSelection(out IShellItem item);

		void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);

		void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);

		void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);

		void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);

		void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);

		void GetResult(out IShellItem result);

		void AddPlace(IShellItem folder, uint placement);

		void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);

		void Close(int result);

		void SetClientGuid(ref Guid guid);

		void ClearClientData();

		void SetFilter(IntPtr filter);
	}

	public const string Title = "选择 B30 导出文件夹";

	private static int _busy;

	[DllImport("ole32.dll")]
	private static extern int CoInitializeEx(IntPtr reserved, uint mode);

	[DllImport("ole32.dll")]
	private static extern void CoUninitialize();

	[DllImport("user32.dll")]
	private static extern IntPtr GetForegroundWindow();

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellItem item);

	public static string Browse(string initialDirectory, IntPtr? owner = null)
	{
		if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
		{
			throw new InvalidOperationException("文件夹选择窗口已打开，请先完成或取消选择");
		}
		string selected = null;
		Exception failure = null;
		IntPtr parent = owner ?? GetForegroundWindow();
		string language = AppearanceStore.Current.InterfaceLanguage;
		Thread thread = new Thread(() =>
		{
			bool flag = false;
			IFileDialog fileDialog = null;
			IShellItem item = null;
			IShellItem result = null;
			try
			{
				Marshal.ThrowExceptionForHR(CoInitializeEx(IntPtr.Zero, 2u));
				flag = true;
				fileDialog = (IFileDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")));
				fileDialog.GetOptions(out var options);
				fileDialog.SetOptions(options | 0x20 | 0x40 | 8 | 0x800 | 0x2000000);
				fileDialog.SetTitle((language == "en") ? "Choose B30 export folder" : ((language == "ja") ? "B30 の出力フォルダーを選択" : "选择 B30 导出文件夹"));
				fileDialog.SetOkButtonLabel((language == "en") ? "Select folder" : ((language == "ja") ? "フォルダーを選択" : "选择文件夹"));
				string text = initialDirectory;
				while (!string.IsNullOrEmpty(text) && !Directory.Exists(text))
				{
					text = Path.GetDirectoryName(text);
				}
				if (!string.IsNullOrEmpty(text))
				{
					Guid iid = typeof(IShellItem).GUID;
					if (SHCreateItemFromParsingName(text, IntPtr.Zero, ref iid, out item) == 0)
					{
						fileDialog.SetFolder(item);
					}
				}
				int num = fileDialog.Show(parent);
				if (num == -2147023673)
				{
					return;
				}
				Marshal.ThrowExceptionForHR(num);
				fileDialog.GetResult(out result);
				result.GetDisplayName(2147844096u, out var name);
				try
				{
					selected = B30ExportFiles.NormalizeDirectory(Marshal.PtrToStringUni(name));
				}
				finally
				{
					Marshal.FreeCoTaskMem(name);
				}
			}
			catch (Exception ex)
			{
				failure = ex;
			}
			finally
			{
				if (result != null)
				{
					Marshal.FinalReleaseComObject(result);
				}
				if (item != null && item != result)
				{
					Marshal.FinalReleaseComObject(item);
				}
				if (fileDialog != null)
				{
					Marshal.FinalReleaseComObject(fileDialog);
				}
				if (flag)
				{
					CoUninitialize();
				}
			}
		})
		{
			IsBackground = true,
			Name = "FrozenRA export folder picker"
		};
		try
		{
			thread.SetApartmentState(ApartmentState.STA);
			thread.Start();
			thread.Join();
		}
		finally
		{
			Interlocked.Exchange(ref _busy, 0);
		}
		if (failure != null)
		{
			throw new InvalidOperationException("无法选择导出文件夹：" + failure.Message, failure);
		}
		return selected;
	}
}
