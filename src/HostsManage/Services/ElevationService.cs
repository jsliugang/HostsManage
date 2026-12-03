using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace HostsManage.Services;

public sealed record ElevationResult(bool Started, string Message);

public sealed class ElevationService
{
    private const uint TokenQuery = 0x0008;
    private const int TokenIntegrityLevel = 25;
    private const int IntegrityHigh = 0x3000;

    private readonly AppLogger _logger;

    public ElevationService(AppLogger logger)
    {
        _logger = logger;
        IsInAdministratorsGroup = CheckAdministratorsGroup();
        IntegrityRid = GetIntegrityLevelRid();
        IsAdministrator = IsInAdministratorsGroup && IntegrityRid >= IntegrityHigh;
        _logger.Info(
            $"权限检测：管理员组={IsInAdministratorsGroup}，完整性级别={FormatIntegrity(IntegrityRid)}，有效管理员={IsAdministrator}");
    }

    /// <summary>当前进程是否处于有效的高完整性管理员上下文。</summary>
    public bool IsAdministrator { get; }

    /// <summary>当前账户是否属于 Administrators 组（不代表令牌已提升）。</summary>
    public bool IsInAdministratorsGroup { get; }

    /// <summary>令牌完整性级别 RID，例如 0x1000=Low、0x2000=Medium、0x3000=High。</summary>
    public int IntegrityRid { get; }

    public string PermissionText
    {
        get
        {
            if (IsAdministrator)
            {
                return "管理员权限";
            }

            return IsInAdministratorsGroup ? "受限管理员" : "标准权限";
        }
    }

    public string PermissionHint
    {
        get
        {
            if (IsAdministrator)
            {
                return "可读写 hosts 与 Nginx 配置";
            }

            return IsInAdministratorsGroup
                ? "当前为受限令牌，修改系统文件需提权"
                : "修改系统文件前请先提权";
        }
    }

    public string IntegrityText => FormatIntegrity(IntegrityRid);

    public ElevationResult RestartElevated()
    {
        try
        {
            var processPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(processPath))
            {
                return new ElevationResult(false, "无法确定当前程序路径。");
            }

            var startInfo = new ProcessStartInfo
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory
            };

            if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                var assemblyPath = Assembly.GetEntryAssembly()?.Location;
                if (string.IsNullOrWhiteSpace(assemblyPath))
                {
                    return new ElevationResult(false, "无法确定当前程序入口。");
                }

                startInfo.FileName = processPath;
                startInfo.Arguments = $"\"{assemblyPath}\"";
            }
            else
            {
                startInfo.FileName = processPath;
            }

            Process.Start(startInfo);
            _logger.Info("已请求以管理员身份重新启动。");
            return new ElevationResult(true, "已请求管理员权限，请在 UAC 提示中确认。");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            _logger.Warning("用户取消了管理员权限请求。");
            return new ElevationResult(false, "已取消管理员权限请求。");
        }
        catch (Exception ex)
        {
            _logger.Error("以管理员身份重新启动失败。", ex);
            return new ElevationResult(false, $"提权失败：{ex.Message}");
        }
    }

    private static bool CheckAdministratorsGroup()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static int GetIntegrityLevelRid()
    {
        var token = IntPtr.Zero;
        var buffer = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out token))
            {
                return -1;
            }

            // 第一次调用用于获取缓冲区长度，Windows 会返回 ERROR_INSUFFICIENT_BUFFER。
            // 因此不能把返回 false 直接当作失败，只检查 requiredLength。
            GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out var requiredLength);
            if (requiredLength <= 0)
            {
                return -1;
            }

            buffer = Marshal.AllocHGlobal(requiredLength);
            if (!GetTokenInformation(token, TokenIntegrityLevel, buffer, requiredLength, out _))
            {
                return -1;
            }

            var label = Marshal.PtrToStructure<SidAndAttributes>(buffer);
            if (label.Sid == IntPtr.Zero)
            {
                return -1;
            }

            var countPointer = GetSidSubAuthorityCount(label.Sid);
            if (countPointer == IntPtr.Zero)
            {
                return -1;
            }

            var subAuthorityCount = Marshal.ReadByte(countPointer);
            if (subAuthorityCount == 0)
            {
                return -1;
            }

            var ridPointer = GetSidSubAuthority(label.Sid, subAuthorityCount - 1);
            return ridPointer == IntPtr.Zero ? -1 : Marshal.ReadInt32(ridPointer);
        }
        catch
        {
            return -1;
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }

            if (token != IntPtr.Zero)
            {
                CloseHandle(token);
            }
        }
    }

    private static string FormatIntegrity(int rid) => rid switch
    {
        -1 => "未知",
        0x0000 => "Untrusted",
        0x1000 => "Low",
        0x2000 => "Medium",
        0x2100 => "Medium Plus",
        0x3000 => "High",
        0x4000 => "System",
        0x5000 => "Protected",
        _ => $"0x{rid:X4}"
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes
    {
        public IntPtr Sid;
        public uint Attributes;
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        IntPtr tokenInformation,
        int tokenInformationLength,
        out int returnLength);

    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);

    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthority(IntPtr sid, int subAuthorityIndex);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
}
