using System.Net;
using System.Net.Sockets;
namespace NetRedirect.Engine;

public enum FailoverRecoveryAction
{
    NoStateFound,
    ActiveStateRequiresInspection,
    InterruptedOperationRequiresInspection,
    ManualInterventionRequired,
    BackupAvailableForManualReview,
    BlockedInvalidState
}

public sealed class FailoverRecoveryAssessment
{
    public FailoverRecoveryAction Action { get; init; }

    public FailoverState? State { get; init; }

    public string Message { get; init; } = string.Empty;
}

public static class FailoverRecoveryAnalyzer
{
    public static FailoverRecoveryAssessment Analyze(
        FailoverStateLoadResult primary,
        FailoverStateLoadResult backup)
    {
        ArgumentNullException.ThrowIfNull(primary);
        ArgumentNullException.ThrowIfNull(backup);

        if (HasInconsistentResult(primary) ||
            HasInconsistentResult(backup) ||
            HasInvalidOperationId(primary) ||
            HasInvalidOperationId(backup))
        {
            return new FailoverRecoveryAssessment
            {
                Action = FailoverRecoveryAction.BlockedInvalidState,
                State = null,
                Message =
                    "Os resultados de leitura possuem informações " +
                    "inconsistentes. Operações bloqueadas."
            };
        }

        // O arquivo principal válido é sempre a fonte prioritária.
        if (primary.IsValid && primary.State is not null)
        {
            var state = primary.State;

            string backupWarning =
                backup.Exists && !backup.IsValid
                    ? " O backup também está inválido."
                    : string.Empty;

            return state.Status switch
            {
                FailoverOperationStatus.Active =>
                    new FailoverRecoveryAssessment
                    {
                        Action = FailoverRecoveryAction
                            .ActiveStateRequiresInspection,
                        State = state,
                        Message =
                            "Existe uma operação registrada como ativa. " +
                            "É necessário comparar o estado salvo com as " +
                            "interfaces atuais antes de qualquer alteração." +
                            backupWarning
                    },

                FailoverOperationStatus.Preparing or
                FailoverOperationStatus.Applying or
                FailoverOperationStatus.Recovering =>
                    new FailoverRecoveryAssessment
                    {
                        Action = FailoverRecoveryAction
                            .InterruptedOperationRequiresInspection,
                        State = state,
                        Message =
                            $"A operação foi encontrada no estado " +
                            $"{state.Status}. Pode ter sido interrompida. " +
                            "Nenhuma alteração de rede será executada." +
                            backupWarning
                    },

                FailoverOperationStatus.RecoveryRequired or
                FailoverOperationStatus.Failed =>
                    new FailoverRecoveryAssessment
                    {
                        Action = FailoverRecoveryAction
                            .ManualInterventionRequired,
                        State = state,
                        Message =
                            $"O estado registrado é {state.Status}. " +
                            "É necessária uma análise controlada antes " +
                            "de continuar." +
                            backupWarning
                    },

                _ =>
                    new FailoverRecoveryAssessment
                    {
                        Action = FailoverRecoveryAction
                            .BlockedInvalidState,
                        State = null,
                        Message =
                            "O estado principal possui uma situação " +
                            "não reconhecida. Operações bloqueadas."
                    }
            };
        }

        // Um backup válido nunca é restaurado automaticamente.
        if (backup.IsValid && backup.State is not null)
        {
            return new FailoverRecoveryAssessment
            {
                Action = FailoverRecoveryAction
                    .BackupAvailableForManualReview,
                State = backup.State,
                Message =
                    "O estado principal não está disponível ou é inválido. " +
                    "Existe um backup válido, mas ele não será restaurado " +
                    "automaticamente. É necessária análise manual."
            };
        }

        // Nenhum arquivo foi encontrado.
        if (!primary.Exists && !backup.Exists)
        {
            return new FailoverRecoveryAssessment
            {
                Action = FailoverRecoveryAction.NoStateFound,
                Message =
                    "Nenhum estado principal ou backup foi encontrado. " +
                    "Não existe recuperação pendente registrada."
            };
        }

        // Há arquivos, mas nenhum estado utilizável.
        return new FailoverRecoveryAssessment
        {
            Action = FailoverRecoveryAction.BlockedInvalidState,
            Message =
                "Os arquivos de estado existentes não puderam ser " +
                "validados. Operações de failover e recuperação " +
                "devem permanecer bloqueadas."
        };
    }

    private static bool HasInconsistentResult(
        FailoverStateLoadResult result)
    {
        if (!result.Exists &&
            (result.IsValid || result.State is not null))
        {
            return true;
        }

        if (result.IsValid && result.State is null)
        {
            return true;
        }

        return false;
    }

    private static bool HasInvalidOperationId(
        FailoverStateLoadResult result)
    {
        if (!result.IsValid || result.State is null)
        {
            return false;
        }

        var state = result.State;

        if (state.Primary is null || state.Backup is null)
        {
            return true;
        }

               // AdapterId vazio não é permitido.
        if (string.IsNullOrWhiteSpace(state.Primary.AdapterId) ||
            string.IsNullOrWhiteSpace(state.Backup.AdapterId))
        {
            return true;
        }

        // InterfaceAlias vazio não é permitido.
        if (string.IsNullOrWhiteSpace(state.Primary.InterfaceAlias) ||
            string.IsNullOrWhiteSpace(state.Backup.InterfaceAlias))
        {
                return true;
        }

            // InterfaceIndex deve ser maior que zero.
        if (state.Primary.InterfaceIndex <= 0 ||
            state.Backup.InterfaceIndex <= 0)
        {
                return true;
        }

        // Gateway deve ser um IPv4 válido e não pode ser 0.0.0.0.
        if (!IPAddress.TryParse(state.Primary.Gateway, out var primaryGateway) ||
            primaryGateway.AddressFamily != AddressFamily.InterNetwork ||
            primaryGateway.Equals(IPAddress.Any) ||
           !IPAddress.TryParse(state.Backup.Gateway, out var backupGateway) ||
           backupGateway.AddressFamily != AddressFamily.InterNetwork ||
           backupGateway.Equals(IPAddress.Any))
        {
               return true;
        }

        if ((state.Primary.OriginalAutomaticMetric != "Enabled" &&
             state.Primary.OriginalAutomaticMetric != "Disabled") ||
            (state.Backup.OriginalAutomaticMetric != "Enabled" &&
            state.Backup.OriginalAutomaticMetric != "Disabled"))
        {
               return true;
        }
           
        if (state.Primary.OriginalInterfaceMetric < 1 ||
            state.Primary.OriginalInterfaceMetric > 9999 ||
            state.Backup.OriginalInterfaceMetric < 1 ||
            state.Backup.OriginalInterfaceMetric > 9999)
        {
               return true;
        }

        if (state.Primary.AppliedInterfaceMetric < 1 ||
            state.Primary.AppliedInterfaceMetric > 9999 ||
            state.Backup.AppliedInterfaceMetric < 1 ||
            state.Backup.AppliedInterfaceMetric > 9999)
        {
                return true;
        }

        // AdapterId duplicado não é permitido.
        if (state.Primary.AdapterId == state.Backup.AdapterId)
        {
            return true;
        }

        // InterfaceIndex duplicado não é permitido.

        if (state.Primary.InterfaceIndex == state.Backup.InterfaceIndex)
        {
            return true;
        }

        if (string.Equals(
            state.Primary.InterfaceAlias,
            state.Backup.InterfaceAlias,
            StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(state.IntendedActiveAdapterId) ||
            (state.IntendedActiveAdapterId != state.Primary.AdapterId &&
             state.IntendedActiveAdapterId != state.Backup.AdapterId))
        {
            return true;
        }

        return state.Version != 1 ||
               state.OperationId == Guid.Empty ||
               state.CreatedAt == default ||
               state.UpdatedAt == default ||
               state.UpdatedAt < state.CreatedAt;
    }
}

