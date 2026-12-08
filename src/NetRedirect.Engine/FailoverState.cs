
namespace NetRedirect.Engine;

public enum FailoverOperationStatus
{
    None,
    Preparing,
    Applying,
    Active,
    Recovering,
    RecoveryRequired,
    Failed
}

public sealed class FailoverInterfaceState
{
    public string AdapterId { get; set; } = string.Empty;
    public string InterfaceAlias { get; set; } = string.Empty;
    public int InterfaceIndex { get; set; }
    public string Gateway { get; set; } = string.Empty;

    public int OriginalInterfaceMetric { get; set; }
    public string OriginalAutomaticMetric { get; set; } = string.Empty;

    public int AppliedInterfaceMetric { get; set; }
    public string AppliedAutomaticMetric { get; set; } = "Disabled";
}

public sealed class FailoverState
{
    public int Version { get; set; } = 1;
    public Guid OperationId { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public FailoverOperationStatus Status { get; set; } = FailoverOperationStatus.None;
    public string? IntendedActiveAdapterId { get; set; }
    public FailoverInterfaceState? Primary { get; set; }
    public FailoverInterfaceState? Backup { get; set; }
}
