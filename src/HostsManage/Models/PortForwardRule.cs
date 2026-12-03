using System.Text.Json.Serialization;

namespace HostsManage.Models;

public sealed class PortForwardRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string ListenAddress { get; set; } = "0.0.0.0";
    public int ListenPort { get; set; }
    public string TargetAddress { get; set; } = "127.0.0.1";
    public int TargetPort { get; set; }
    public bool Enabled { get; set; } = true;
    public string Note { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    [JsonIgnore]
    public bool SystemApplied { get; set; }

    [JsonIgnore]
    public string EndpointText => $"{ListenAddress}:{ListenPort}";

    [JsonIgnore]
    public string TargetText => $"{TargetAddress}:{TargetPort}";

    [JsonIgnore]
    public string ForwardText => $"{EndpointText}  →  {TargetText}";

    [JsonIgnore]
    public string StateText => Enabled
        ? SystemApplied ? "运行中" : "已启用（等待系统应用）"
        : "已暂停";

    [JsonIgnore]
    public string NoteShort
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Note))
            {
                return "无备注";
            }

            var value = Note.Replace("\r", " ").Replace("\n", " ").Trim();
            return value.Length <= 90 ? value : value[..90] + "…";
        }
    }

    [JsonIgnore]
    public bool CanEnable => !Enabled || !SystemApplied;
    [JsonIgnore]
    public bool CanPause => Enabled || SystemApplied;

    public PortForwardRule Clone()
    {
        return new PortForwardRule
        {
            Id = Id,
            Name = Name,
            ListenAddress = ListenAddress,
            ListenPort = ListenPort,
            TargetAddress = TargetAddress,
            TargetPort = TargetPort,
            Enabled = Enabled,
            Note = Note,
            CreatedAt = CreatedAt,
            UpdatedAt = UpdatedAt,
            SystemApplied = SystemApplied
        };
    }
}

public sealed record PortProxyEndpoint(
    string ListenAddress,
    int ListenPort,
    string TargetAddress,
    int TargetPort);
