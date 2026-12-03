using System.Text.Json;
using System.Text.Json.Serialization;
using HostsManage.Models;

namespace HostsManage.Services;

public sealed class SslCertificateStore
{
    private readonly AppPaths _paths;
    private readonly AppLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public SslCertificateStore(AppPaths paths, AppLogger logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public string FilePath => Path.Combine(_paths.RootDirectory, "ssl-certificates.json");

    public async Task<List<SslCertificateRecord>> LoadAsync(CancellationToken cancellationToken = default)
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

    public async Task UpsertAsync(SslCertificateRecord record, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var records = await LoadCoreAsync(cancellationToken);
            var index = records.FindIndex(item => item.Id == record.Id);
            Normalize(record);
            if (index >= 0)
            {
                records[index] = record;
            }
            else
            {
                records.Add(record);
            }

            await SaveCoreAsync(records, cancellationToken);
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
            var records = await LoadCoreAsync(cancellationToken);
            records.RemoveAll(item => item.Id == id);
            await SaveCoreAsync(records, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<SslCertificateRecord>> LoadCoreAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(FilePath))
        {
            return new List<SslCertificateRecord>();
        }

        try
        {
            var json = await File.ReadAllTextAsync(FilePath, cancellationToken);
            var records = JsonSerializer.Deserialize<List<SslCertificateRecord>>(json, JsonOptions)
                          ?? new List<SslCertificateRecord>();
            foreach (var record in records)
            {
                Normalize(record);
            }

            return records;
        }
        catch (Exception ex)
        {
            _logger.Error("读取 SSL 证书记录失败。", ex);
            return new List<SslCertificateRecord>();
        }
    }

    private async Task SaveCoreAsync(List<SslCertificateRecord> records, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_paths.RootDirectory);
        var temp = FilePath + ".tmp";
        var json = JsonSerializer.Serialize(records, JsonOptions);
        await File.WriteAllTextAsync(temp, json, cancellationToken);
        File.Move(temp, FilePath, overwrite: true);
    }

    public static void Normalize(SslCertificateRecord record)
    {
        record.Domains ??= string.Empty;
        record.Email ??= string.Empty;
        record.Domains = string.Join(" ", record.DomainList);
        record.Email = record.Email.Trim();
        record.FriendlyName = string.IsNullOrWhiteSpace(record.FriendlyName)
            ? $"hm-{record.Id:N}"
            : record.FriendlyName.Trim();
        record.RenewBeforeDays = record.RenewBeforeDays is < 1 or > 120 ? 30 : record.RenewBeforeDays;
        record.ProtectedCredentials ??= string.Empty;
        record.LastMessage ??= string.Empty;
        record.DeploySiteName ??= string.Empty;
        record.CertificateDirectory ??= string.Empty;
        record.FullChainPath ??= string.Empty;
        record.PrivateKeyPath ??= string.Empty;
        record.CertificatePath ??= string.Empty;
        record.ChainPath ??= string.Empty;
        record.Issuer ??= string.Empty;
        if (record.NotAfter is not null)
        {
            record.StoredStatus = record.NotAfter <= DateTime.Now
                ? CertificateLifecycleStatus.Expired
                : record.StoredStatus == CertificateLifecycleStatus.Error
                    ? CertificateLifecycleStatus.Error
                    : CertificateLifecycleStatus.Valid;
        }
    }
}
