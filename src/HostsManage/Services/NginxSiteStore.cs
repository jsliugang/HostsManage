using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using HostsManage.Models;

namespace HostsManage.Services;

public sealed class NginxSiteStore
{
    private readonly AppPaths _paths;
    private readonly AppLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public NginxSiteStore(AppPaths paths, AppLogger logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public async Task<List<NginxSite>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await LoadCoreAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task UpsertAsync(NginxSite site, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var sites = await LoadCoreAsync(cancellationToken);
            var index = sites.FindIndex(item => item.Id == site.Id);
            if (index >= 0)
            {
                sites[index] = site;
            }
            else
            {
                sites.Add(site);
            }

            await SaveCoreAsync(sites, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var sites = await LoadCoreAsync(cancellationToken);
            sites.RemoveAll(item => item.Id == id);
            await SaveCoreAsync(sites, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<NginxSite>> LoadCoreAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_paths.SitesFile))
        {
            return new List<NginxSite>();
        }

        try
        {
            var json = await File.ReadAllTextAsync(_paths.SitesFile, cancellationToken);
            var sites = JsonSerializer.Deserialize<List<NginxSite>>(json, _jsonOptions) ?? new List<NginxSite>();
            foreach (var site in sites)
            {
                site.HttpPort = Math.Clamp(site.HttpPort, 1, 65535);
                site.HttpsPort = Math.Clamp(site.HttpsPort, 1, 65535);
                site.Name ??= string.Empty;
                site.Domains ??= string.Empty;
                site.RootPath ??= string.Empty;
                site.ProxyTarget ??= string.Empty;
                site.CertificatePath ??= string.Empty;
                site.CertificateKeyPath ??= string.Empty;
                site.IndexFiles = string.IsNullOrWhiteSpace(site.IndexFiles) ? "index.html index.htm" : site.IndexFiles;
                site.AccessLogPath ??= string.Empty;
                site.ErrorLogPath ??= string.Empty;
                site.ConfigFileNameOverride ??= string.Empty;
                site.ErrorLogLevel = site.ErrorLogLevel switch
                {
                    "debug" or "info" or "notice" or "warn" or "error" or "crit" or "alert" or "emerg" => site.ErrorLogLevel,
                    _ => "warn"
                };
            }

            return sites;
        }
        catch (Exception ex)
        {
            _logger.Error("读取 Nginx 站点配置失败。", ex);
            try
            {
                var corruptPath = _paths.SitesFile + $".corrupt-{DateTime.Now:yyyyMMddHHmmss}";
                File.Copy(_paths.SitesFile, corruptPath, overwrite: true);
            }
            catch
            {
                // ignored
            }

            return new List<NginxSite>();
        }
    }

    private async Task SaveCoreAsync(List<NginxSite> sites, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_paths.RootDirectory);
        var json = JsonSerializer.Serialize(sites, _jsonOptions);
        var tempPath = _paths.SitesFile + ".tmp";
        await File.WriteAllTextAsync(tempPath, json, cancellationToken);
        File.Move(tempPath, _paths.SitesFile, overwrite: true);
    }
}
