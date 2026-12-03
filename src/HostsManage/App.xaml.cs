using System.Windows;
using System.Windows.Threading;
using HostsManage.Services;
using HostsManage.ViewModels;
using HostsManage.Views;

namespace HostsManage;

public partial class App : Application
{
    public static AppPaths Paths { get; private set; } = null!;
    public static AppLogger Logger { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        try
        {
            Paths = AppPaths.CreateDefault();
            Paths.EnsureCreated();
            Logger = new AppLogger(Paths);

            var settings = new AppSettingsService(Paths, Logger);
            settings.Load();

            var processRunner = new ProcessRunner();
            var backups = new BackupService(Paths, settings, Logger);
            var hostsService = new HostsFileService(Paths, backups, Logger);
            var dnsService = new DnsService(processRunner, Logger);
            var elevation = new ElevationService(Logger);
            var certificates = new CertificateService(Paths, Logger);
            var siteStore = new NginxSiteStore(Paths, Logger);
            var nginxProcess = new NginxProcessService(settings, processRunner, Logger);
            var nginxConfig = new NginxConfigService(backups, nginxProcess, Logger);
            var nginxSites = new NginxSiteService(siteStore, nginxConfig, nginxProcess, settings, backups, Logger);
            var notifications = new NotificationService();
            var dialogs = new DialogService(Paths, certificates, hostsService, dnsService, elevation);

            var dashboard = new DashboardViewModel(
                hostsService, nginxSites, dnsService, elevation, Paths, notifications, dialogs);
            var hosts = new HostsViewModel(hostsService, dnsService, elevation, dialogs, notifications);
            var nginx = new NginxViewModel(nginxSites, settings, elevation, dialogs, notifications);
            var sslStore = new SslCertificateStore(Paths, Logger);
            var winAcme = new WinAcmeService(Paths, processRunner, Logger);
            var sslService = new SslCertificateService(
                Paths, sslStore, new SecretProtector(), winAcme, nginxSites, processRunner, Logger);
            var certificateViewModel = new CertificateViewModel(sslService, nginxSites, dialogs, notifications);
            var portStore = new PortForwardStore(Paths, Logger);
            var portService = new PortForwardService(Paths, portStore, processRunner, Logger);
            var portForwarding = new PortForwardingViewModel(portService, elevation, dialogs, notifications);
            var notesStore = new NotesStore(Paths, Logger);
            var notes = new NotesViewModel(notesStore, dialogs, notifications);
            var knowledge = new KnowledgeViewModel(new KnowledgeBaseService(), notifications);
            var settingsViewModel = new SettingsViewModel(
                settings, Paths, hostsService, nginxSites, nginxProcess, elevation, dialogs, notifications);

            var mainViewModel = new MainViewModel(
                dashboard, hosts, nginx, certificateViewModel, portForwarding, notes, knowledge,
                settingsViewModel, dnsService, elevation, dialogs, notifications);

            var window = new MainWindow
            {
                DataContext = mainViewModel
            };
            MainWindow = window;
            window.Loaded += async (_, _) =>
            {
                try
                {
                    await mainViewModel.InitializeAsync();
                }
                catch (Exception ex)
                {
                    Logger.Error("初始化主界面失败。", ex);
                    notifications.Error($"初始化失败：{ex.Message}");
                }
            };

            window.Show();
        }
        catch (Exception ex)
        {
            var startupLog = Path.Combine(AppContext.BaseDirectory, "startup-error.log");
            try
            {
                File.WriteAllText(startupLog, $"{DateTime.Now:O}{Environment.NewLine}{ex}");
            }
            catch
            {
                // ignored
            }

            MessageBox.Show(
                $"HostsManage 启动失败：{ex.Message}\n\n日志：{startupLog}",
                "HostsManage",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Logger?.Error("UI 线程未处理异常。", e.Exception);
        MessageBox.Show(
            $"发生未处理的错误：{e.Exception.Message}\n\n详细信息已写入日志：{Paths?.LogFile}",
            "HostsManage",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Logger?.Error("应用域未处理异常。", e.ExceptionObject as Exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Logger?.Error("后台任务未处理异常。", e.Exception);
        e.SetObserved();
    }
}
