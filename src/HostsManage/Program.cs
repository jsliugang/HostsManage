using System.Windows;
using HostsManage.Services;

namespace HostsManage;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Any(arg => string.Equals(arg, "--renew-certificates", StringComparison.OrdinalIgnoreCase)))
        {
            return CertificateRenewalCommand.RunAsync().GetAwaiter().GetResult();
        }

        Mutex? singleInstanceMutex = null;
        try
        {
            if (!SingleInstanceService.TryAcquire(out singleInstanceMutex))
            {
                return 0;
            }

            var app = new App();
            app.InitializeComponent();
            app.Run();
        }
        catch (Exception ex)
        {
            try
            {
                File.WriteAllText(
                    Path.Combine(AppContext.BaseDirectory, "startup-error.log"),
                    $"{DateTime.Now:O}{Environment.NewLine}{ex}");
            }
            catch
            {
                // ignored
            }

            MessageBox.Show(
                $"HostsManage 启动失败：{ex.Message}\n\n{ex}",
                "HostsManage",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return 1;
        }
        finally
        {
            if (singleInstanceMutex is not null)
            {
                try
                {
                    singleInstanceMutex.ReleaseMutex();
                }
                catch
                {
                    // ignored
                }

                singleInstanceMutex.Dispose();
            }
        }

        return 0;
    }
}
