
using System.Net;
using System.Net.Sockets;

namespace NetRedirect.Engine;

public static class FailoverStatePreparation
{
    public static bool TryCreate(
        RouteSwitchPlan plan,
        NetworkAdapterInfo primary,
        NetworkAdapterInfo backup,
        out FailoverState? state,
        out string error)
    {
        state = null;
        error = string.Empty;

        if (!plan.IsValid)
        {
            error = "O plano de troca é inválido.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(primary.Id) ||
            string.IsNullOrWhiteSpace(backup.Id) ||
            string.Equals(primary.Id, backup.Id,
                StringComparison.OrdinalIgnoreCase))
        {
            error = "Os adaptadores configurados são inválidos.";
            return false;
        }

        if (!IsValidGateway(primary.Gateway) ||
            !IsValidGateway(backup.Gateway))
        {
            error = "Um dos adaptadores não possui gateway IPv4 válido.";
            return false;
        }

        if (plan.Changes is null || plan.Changes.Count != 2)
        {
            error = "O plano deve conter exatamente duas interfaces.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(plan.TargetInterfaceAlias))
        {
            error = "O plano não identifica a interface de destino.";
            return false;
        }

        var adapters = new[] { primary, backup };

        var targets = adapters
            .Where(adapter => string.Equals(
                adapter.Name,
                plan.TargetInterfaceAlias,
                StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (targets.Count != 1)
        {
            error = "A interface de destino não corresponde a exatamente um adaptador.";
            return false;
        }

        var primaryChanges = plan.Changes
            .Where(change => string.Equals(
                change.InterfaceAlias,
                primary.Name,
                StringComparison.OrdinalIgnoreCase))
            .ToList();

        var backupChanges = plan.Changes
            .Where(change => string.Equals(
                change.InterfaceAlias,
                backup.Name,
                StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (primaryChanges.Count != 1 ||
            backupChanges.Count != 1)
        {
            error = "O plano não corresponde exatamente às duas interfaces configuradas.";
            return false;
        }

        var primaryChange = primaryChanges[0];
        var backupChange = backupChanges[0];

        if (primaryChange.InterfaceIndex <= 0 ||
            backupChange.InterfaceIndex <= 0 ||
            primaryChange.InterfaceIndex == backupChange.InterfaceIndex)
        {
            error = "Os índices das interfaces são inválidos.";
            return false;
        }

        if (!IsValidMetric(primaryChange.CurrentMetric) ||
            !IsValidMetric(primaryChange.DesiredMetric) ||
            !IsValidMetric(backupChange.CurrentMetric) ||
            !IsValidMetric(backupChange.DesiredMetric))
        {
            error = "O plano contém métricas inválidas.";
            return false;
        }

        if (!IsValidAutomaticMetric(primaryChange.CurrentAutomaticMetric) ||
            !IsValidAutomaticMetric(primaryChange.DesiredAutomaticMetric) ||
            !IsValidAutomaticMetric(backupChange.CurrentAutomaticMetric) ||
            !IsValidAutomaticMetric(backupChange.DesiredAutomaticMetric))
        {
            error = "O plano contém configuração AutomaticMetric inválida.";
            return false;
        }

        var target = targets[0];
        DateTimeOffset now = DateTimeOffset.UtcNow;

        state = new FailoverState
        {
            Version = 1,
            OperationId = Guid.NewGuid(),
            CreatedAt = now,
            UpdatedAt = now,
            Status = FailoverOperationStatus.Preparing,
            IntendedActiveAdapterId = target.Id,
            Primary = CreateInterfaceState(primary, primaryChange),
            Backup = CreateInterfaceState(backup, backupChange)
        };

        return true;
    }

    private static bool IsValidGateway(string value)
    {
        return IPAddress.TryParse(value, out var gateway) &&
            gateway.AddressFamily == AddressFamily.InterNetwork &&
            !IPAddress.Any.Equals(gateway);
    }

    private static FailoverInterfaceState CreateInterfaceState(
        NetworkAdapterInfo adapter,
        RouteMetricChange change)
    {
        return new FailoverInterfaceState
        {
            AdapterId = adapter.Id,
            InterfaceAlias = change.InterfaceAlias,
            InterfaceIndex = change.InterfaceIndex,
            Gateway = adapter.Gateway,
           OriginalInterfaceMetric = change.CurrentMetric,
            OriginalAutomaticMetric = change.CurrentAutomaticMetric,
            AppliedInterfaceMetric = change.DesiredMetric,
            AppliedAutomaticMetric = change.DesiredAutomaticMetric
        };
    }

    private static bool IsValidMetric(int metric) =>
        metric >= 1 && metric <= 9999;

    private static bool IsValidAutomaticMetric(string value) =>
        value is "Enabled" or "Disabled";
}
