using System.Runtime.InteropServices;

namespace HostsManage.Services;

/// <summary>
/// 通过 Windows Shell COM API 在现有资源管理器进程中打开目录。
/// 相比 Process.Start("explorer.exe", ...)，在受限/低完整性会话中更可靠：
/// 不会尝试在低完整性令牌下创建新的 explorer.exe 进程。
/// </summary>
public static class ShellFolderLauncher
{
    public static void Open(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("目录路径不能为空。", nameof(path));
        }

        if (!Directory.Exists(path))
        {
            throw new DirectoryNotFoundException($"目录不存在：{path}");
        }

        var itemIdList = IntPtr.Zero;
        try
        {
            var parseResult = SHParseDisplayName(path, IntPtr.Zero, out itemIdList, 0, out _);
            Marshal.ThrowExceptionForHR(parseResult);
            if (itemIdList == IntPtr.Zero)
            {
                throw new InvalidOperationException($"无法解析目录：{path}");
            }

            var openResult = SHOpenFolderAndSelectItems(itemIdList, 0, null, 0);
            Marshal.ThrowExceptionForHR(openResult);
        }
        finally
        {
            if (itemIdList != IntPtr.Zero)
            {
                CoTaskMemFree(itemIdList);
            }
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszName,
        IntPtr pbc,
        out IntPtr ppidl,
        uint sfgaoIn,
        out uint psfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHOpenFolderAndSelectItems(
        IntPtr pidlFolder,
        uint cidl,
        [In, MarshalAs(UnmanagedType.LPArray)] IntPtr[]? apidl,
        uint dwFlags);

    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr pv);
}
