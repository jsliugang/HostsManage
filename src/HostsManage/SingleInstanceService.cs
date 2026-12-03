using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace HostsManage;

internal static class SingleInstanceService
{
    private const string MutexName = @"Local\HostsManage.SingleInstance.6F2E3B14A7C4";
    private const int SwRestore = 9;

    public static bool TryAcquire(out Mutex? mutex)
    {
        mutex = null;
        try
        {
            var createdNew = false;
            var candidate = new Mutex(initiallyOwned: true, MutexName, out createdNew);
            if (createdNew)
            {
                mutex = candidate;
                return true;
            }

            candidate.Dispose();
        }
        catch (UnauthorizedAccessException)
        {
            // 高权限实例创建的 Mutex 可能禁止低权限实例打开；
            // 此时仍按“已有实例”处理，并尝试激活窗口。
        }
        catch (Exception)
        {
            // Mutex 异常不应导致程序完全无法启动。
            // 如果后续发现已有窗口会直接退出，否则允许启动。
            if (TryActivateExistingWindow())
            {
                return false;
            }

            mutex = new Mutex(initiallyOwned: true, MutexName, out _);
            return true;
        }

        TryActivateExistingWindow();
        return false;
    }

    private static bool TryActivateExistingWindow()
    {
        var current = Process.GetCurrentProcess();
        var processName = current.ProcessName;
        for (var attempt = 0; attempt < 30; attempt++)
        {
            foreach (var process in Process.GetProcessesByName(processName))
            {
                try
                {
                    if (process.Id == current.Id)
                    {
                        continue;
                    }

                    process.Refresh();
                    var handle = process.MainWindowHandle;
                    if (handle == IntPtr.Zero)
                    {
                        continue;
                    }

                    var title = process.MainWindowTitle;
                    if (!string.Equals(processName, "HostsManage", StringComparison.OrdinalIgnoreCase) &&
                        !title.Contains("HostsManage", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    ShowWindowAsync(handle, SwRestore);
                    SetForegroundWindow(handle);
                    return true;
                }
                catch
                {
                    // 枚举或激活失败时不阻断第二次启动，继续尝试。
                }
                finally
                {
                    process.Dispose();
                }
            }

            Thread.Sleep(100);
        }

        MessageBox.Show(
            "HostsManage 已经在运行，但暂时无法激活现有窗口。\n请在任务栏中切换到 HostsManage。",
            "HostsManage",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
        return false;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
