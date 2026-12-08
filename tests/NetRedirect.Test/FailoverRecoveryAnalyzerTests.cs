
using NetRedirect.Engine;


internal static class FailoverRecoveryAnalyzerTests
{
    public static void Run(Action<string, Action> runTest)
    {
        runTest("Recuperação sem arquivos de estado", () =>
        {
            var result = Analyze(
                LoadResult(false, false),
                LoadResult(false, false));

            AssertEqual(
                FailoverRecoveryAction.NoStateFound,
                result.Action);
        });

        runTest("Estado Active exige inspeção", () =>
        {
            var result = Analyze(
                LoadResult(true, true, CreateState(
                    FailoverOperationStatus.Active)),
                LoadResult(false, false));

            AssertEqual(
                FailoverRecoveryAction.ActiveStateRequiresInspection,
                result.Action);
        });

        runTest("Estado Preparing exige inspeção", () =>
        {
            AssertInterrupted(FailoverOperationStatus.Preparing);
        });

        runTest("Estado Applying exige inspeção", () =>
        {
            AssertInterrupted(FailoverOperationStatus.Applying);
        });

        runTest("Estado Recovering exige inspeção", () =>
        {
            AssertInterrupted(FailoverOperationStatus.Recovering);
        });

        runTest("Estado RecoveryRequired exige intervenção", () =>
        {
            var result = Analyze(
                LoadResult(true, true, CreateState(
                    FailoverOperationStatus.RecoveryRequired)),
                LoadResult(false, false));

            AssertEqual(
                FailoverRecoveryAction.ManualInterventionRequired,
                result.Action);
        });

        runTest("Estado Failed exige intervenção", () =>
        {
            var result = Analyze(
                LoadResult(true, true, CreateState(
                    FailoverOperationStatus.Failed)),
                LoadResult(false, false));

            AssertEqual(
                FailoverRecoveryAction.ManualInterventionRequired,
                result.Action);
        });

                runTest("Status desconhecido bloqueia recuperação", () =>
        {
            var result = Analyze(
                LoadResult(true, true, CreateState(
                    (FailoverOperationStatus)999)),
                LoadResult(false, false));

            AssertEqual(
                FailoverRecoveryAction.BlockedInvalidState,
                result.Action);
        });

                runTest("OperationId vazio bloqueia recuperação", () =>
        {
            var state = CreateState(
                FailoverOperationStatus.Active);

            state = new FailoverState
            {
                Version = state.Version,
                OperationId = Guid.Empty,
                CreatedAt = state.CreatedAt,
                UpdatedAt = state.UpdatedAt,
                Status = state.Status,
                IntendedActiveAdapterId = state.IntendedActiveAdapterId,
                Primary = state.Primary,
                Backup = state.Backup
            };

            var result = Analyze(
                LoadResult(true, true, state),
                LoadResult(false, false));

            AssertEqual(
                FailoverRecoveryAction.BlockedInvalidState,
                result.Action);

            AssertEqual<FailoverState?>(null, result.State);
        });

                runTest("UpdatedAt anterior a CreatedAt bloqueia recuperação", () =>
        {
            var state = CreateState(
                FailoverOperationStatus.Active);

            state.UpdatedAt = state.CreatedAt.AddSeconds(-1);

            var result = Analyze(
                LoadResult(true, true, state),
                LoadResult(false, false));

            AssertEqual(
                FailoverRecoveryAction.BlockedInvalidState,
                result.Action);

            AssertEqual<FailoverState?>(null, result.State);
        });

                runTest("Versão de estado desconhecida bloqueia recuperação", () =>
        {
            var state = CreateState(
                FailoverOperationStatus.Active);

            state.Version = 999;

            var result = Analyze(
                LoadResult(true, true, state),
                LoadResult(false, false));

            AssertEqual(
                FailoverRecoveryAction.BlockedInvalidState,
                result.Action);

            AssertEqual<FailoverState?>(null, result.State);
        });

                runTest("Interface principal ausente bloqueia recuperação", () =>
        {
            var state = CreateState(
                FailoverOperationStatus.Active);

            state.Primary = null;

            var result = Analyze(
                LoadResult(true, true, state),
                LoadResult(false, false));

            AssertEqual(
                FailoverRecoveryAction.BlockedInvalidState,
                result.Action);

            AssertEqual<FailoverState?>(null, result.State);
        });

        runTest("Interface reserva ausente bloqueia recuperação", () =>
{
    var state = CreateState(
        FailoverOperationStatus.Active);

    state.Backup = null;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});

        runTest("Backup válido não é restaurado automaticamente", () =>
        {
            var result = Analyze(
                LoadResult(true, false),
                LoadResult(true, true, CreateState(
                    FailoverOperationStatus.Active)));

            AssertEqual(
                FailoverRecoveryAction.BackupAvailableForManualReview,
                result.Action);

            AssertEqual(
                FailoverOperationStatus.Active,
                result.State!.Status);
        });

                runTest("Principal válido prevalece quando backup possui outra operação", () =>
        {
            var primaryState = CreateState(
                FailoverOperationStatus.Active);

            var backupState = CreateState(
                FailoverOperationStatus.Active);

            var result = Analyze(
                LoadResult(true, true, primaryState),
                LoadResult(true, true, backupState));

            AssertEqual(
                FailoverRecoveryAction.ActiveStateRequiresInspection,
                result.Action);

            AssertEqual(
                primaryState.OperationId,
                result.State!.OperationId);
        });

                runTest("Backup válido de outra operação fica disponível para análise manual", () =>
        {
            var primaryState = CreateState(
                FailoverOperationStatus.Failed);

            var backupState = CreateState(
                FailoverOperationStatus.Active);

            var result = Analyze(
                LoadResult(true, false, primaryState),
                LoadResult(true, true, backupState));

            AssertEqual(
                FailoverRecoveryAction.BackupAvailableForManualReview,
                result.Action);

            AssertEqual(
                backupState.OperationId,
                result.State!.OperationId);
        });

        runTest("Principal ausente com backup válido exige análise", () =>
        {
            var result = Analyze(
                LoadResult(false, false),
                LoadResult(true, true, CreateState(
                    FailoverOperationStatus.Active)));

            AssertEqual(
                FailoverRecoveryAction.BackupAvailableForManualReview,
                result.Action);
        });

        runTest("Principal e backup inválidos bloqueiam operações", () =>
        {
            var result = Analyze(
                LoadResult(true, false),
                LoadResult(true, false));

            AssertEqual(
                FailoverRecoveryAction.BlockedInvalidState,
                result.Action);
        });

        runTest("Principal válido prevalece sobre backup inválido", () =>
        {
            var result = Analyze(
                LoadResult(true, true, CreateState(
                    FailoverOperationStatus.Active)),
                LoadResult(true, false));

            AssertEqual(
                FailoverRecoveryAction.ActiveStateRequiresInspection,
                result.Action);
        });

        runTest("Principal marcado válido sem estado bloqueia recuperação", () =>
{
    var result = Analyze(
        LoadResult(true, true, null),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);
});

runTest("Principal inválido com estado preenchido não é utilizado", () =>
{
    var result = Analyze(
        LoadResult(true, false, CreateState(
            FailoverOperationStatus.Active)),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(
        null,
        result.State);
});
     
             runTest("Principal inexistente marcado como válido bloqueia recuperação", () =>
        {
            var result = Analyze(
                LoadResult(false, true, CreateState(
                    FailoverOperationStatus.Active)),
                LoadResult(false, false));

            AssertEqual(
                FailoverRecoveryAction.BlockedInvalidState,
                result.Action);

            AssertEqual<FailoverState?>(null, result.State);
        });

        runTest("Principal inexistente com estado preenchido bloqueia recuperação", () =>
        {
            var result = Analyze(
                LoadResult(false, false, CreateState(
                    FailoverOperationStatus.Active)),
                LoadResult(false, false));

            AssertEqual(
                FailoverRecoveryAction.BlockedInvalidState,
                result.Action);

            AssertEqual<FailoverState?>(null, result.State);
        });

        runTest("Backup inexistente marcado como válido bloqueia recuperação", () =>
        {
            var result = Analyze(
                LoadResult(false, false),
                LoadResult(false, true, CreateState(
                    FailoverOperationStatus.Active)));

            AssertEqual(
                FailoverRecoveryAction.BlockedInvalidState,
                result.Action);

            AssertEqual<FailoverState?>(null, result.State);
        });

        runTest("Backup inexistente com estado preenchido bloqueia recuperação", () =>
        {
            var result = Analyze(
                LoadResult(false, false),
                LoadResult(false, false, CreateState(
                    FailoverOperationStatus.Active)));

            AssertEqual(
                FailoverRecoveryAction.BlockedInvalidState,
                result.Action);

            AssertEqual<FailoverState?>(null, result.State);
        }); 
        

        runTest("Adaptador ativo pretendido inexistente bloqueia recuperação", () =>
       {
            var state = CreateState(
                FailoverOperationStatus.Active);

            state.IntendedActiveAdapterId = "ADAPTER-INEXISTENTE";

            var result = Analyze(
                LoadResult(true, true, state),
                LoadResult(false, false));

            AssertEqual(
                FailoverRecoveryAction.BlockedInvalidState,
                result.Action);

        AssertEqual<FailoverState?>(null, result.State);
});

        runTest("Interfaces com AdapterId duplicado bloqueiam recuperação", () =>
{
    var state = CreateState(
        FailoverOperationStatus.Active);

    state.Backup!.AdapterId = state.Primary!.AdapterId;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
    });
     

     runTest("Interfaces com InterfaceIndex duplicado bloqueiam recuperação", () =>
{
    var state = CreateState(
        FailoverOperationStatus.Active);

    state.Backup!.InterfaceIndex =
        state.Primary!.InterfaceIndex;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});
    
    runTest("Interfaces com InterfaceAlias duplicado ignorando maiúsculas bloqueiam recuperação", () =>
{
    var state = CreateState(
        FailoverOperationStatus.Active);

    state.Backup!.InterfaceAlias =
        state.Primary!.InterfaceAlias.ToUpperInvariant();

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});

    runTest("AdapterId vazio na interface principal bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);

    state.Primary!.AdapterId = "";
    state.IntendedActiveAdapterId = "BACKUP-TEST";

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});
    
    runTest("AdapterId vazio na interface reserva bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);

    state.Backup!.AdapterId = "";

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});

    runTest("InterfaceAlias vazio na interface principal bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary!.InterfaceAlias = "";

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});


    runTest("InterfaceAlias vazio na interface reserva bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup!.InterfaceAlias = "";

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});  
  
    runTest("InterfaceIndex zero na interface principal bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary!.InterfaceIndex = 0;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});

runTest("InterfaceIndex no mínimo representável na interface principal bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary.InterfaceIndex = int.MinValue;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});

    runTest("InterfaceIndex zero na interface reserva bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup!.InterfaceIndex = 0;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});

runTest("InterfaceIndex no mínimo representável na interface reserva bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup.InterfaceIndex = int.MinValue;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});

runTest("InterfaceIndex no mínimo representável na interface reserva bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup.InterfaceIndex = int.MinValue;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});
    
    runTest("Gateway inválido na interface principal bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary!.Gateway = "gateway-invalido";

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
}); 
    
    runTest("Gateway inválido na interface reserva bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup!.Gateway = "gateway-invalido";

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});
    
    runTest("Gateway 0.0.0.0 na interface principal bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary.Gateway = "0.0.0.0";

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});

    runTest("Gateway 0.0.0.0 na interface reserva bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup!.Gateway = "0.0.0.0";

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});
    
    runTest("Gateway IPv6 na interface principal bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary.Gateway = "::1";

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});
    
    runTest("Gateway IPv6 na interface reserva bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup!.Gateway = "::1";

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});
    
    runTest("OriginalAutomaticMetric inválido na interface principal bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary.OriginalAutomaticMetric = "ValorInvalido";

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});
    runTest("OriginalAutomaticMetric inválido na interface reserva bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup!.OriginalAutomaticMetric = "ValorInvalido";

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});
    
    runTest("OriginalInterfaceMetric abaixo do mínimo na interface principal bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary.OriginalInterfaceMetric = 0;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});
     
    runTest("OriginalInterfaceMetric abaixo do mínimo na interface reserva bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup.OriginalInterfaceMetric = 0;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});
    
    runTest("OriginalInterfaceMetric acima do máximo na interface principal bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary.OriginalInterfaceMetric = 10000;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});
    
    runTest("OriginalInterfaceMetric acima do máximo na interface reserva bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup.OriginalInterfaceMetric = 10000;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});

    runTest("AppliedInterfaceMetric abaixo do mínimo na interface principal bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary.AppliedInterfaceMetric = 0;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});

    runTest("AppliedInterfaceMetric abaixo do mínimo na interface reserva bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup.AppliedInterfaceMetric = 0;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});

    runTest("AppliedInterfaceMetric acima do máximo na interface principal bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary.AppliedInterfaceMetric = 10000;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});

    runTest("AppliedInterfaceMetric acima do máximo na interface reserva bloqueia recuperação", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup.AppliedInterfaceMetric = 10000;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.BlockedInvalidState,
        result.Action);

    AssertEqual<FailoverState?>(null, result.State);
});

    runTest("OriginalInterfaceMetric no mínimo válido na interface principal permite inspeção", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary.OriginalInterfaceMetric = 1;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.ActiveStateRequiresInspection,
        result.Action);

    AssertEqual(false, result.State is null);
});

    runTest("OriginalInterfaceMetric no mínimo válido na interface reserva permite inspeção", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup.OriginalInterfaceMetric = 1;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.ActiveStateRequiresInspection,
        result.Action);

    AssertEqual(false, result.State is null);
});

    runTest("OriginalInterfaceMetric no máximo válido na interface principal permite inspeção", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary.OriginalInterfaceMetric = 9999;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.ActiveStateRequiresInspection,
        result.Action);

    AssertEqual(false, result.State is null);
});

    runTest("OriginalInterfaceMetric no máximo válido na interface reserva permite inspeção", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup.OriginalInterfaceMetric = 9999;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.ActiveStateRequiresInspection,
        result.Action);

    AssertEqual(false, result.State is null);
});

    runTest("AppliedInterfaceMetric no mínimo válido na interface principal permite inspeção", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary.AppliedInterfaceMetric = 1;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.ActiveStateRequiresInspection,
        result.Action);

    AssertEqual(false, result.State is null);
});

    runTest("AppliedInterfaceMetric no mínimo válido na interface reserva permite inspeção", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup.AppliedInterfaceMetric = 1;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.ActiveStateRequiresInspection,
        result.Action);

    AssertEqual(false, result.State is null);
});

    runTest("AppliedInterfaceMetric no máximo válido na interface principal permite inspeção", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary.AppliedInterfaceMetric = 9999;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.ActiveStateRequiresInspection,
        result.Action);

    AssertEqual(false, result.State is null);
});

    runTest("AppliedInterfaceMetric no máximo válido na interface reserva permite inspeção", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup.AppliedInterfaceMetric = 9999;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.ActiveStateRequiresInspection,
        result.Action);

    AssertEqual(false, result.State is null);
});

    runTest("InterfaceIndex no mínimo válido na interface principal permite inspeção", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary.InterfaceIndex = 1;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.ActiveStateRequiresInspection,
        result.Action);

    AssertEqual(false, result.State is null);
});

    runTest("InterfaceIndex no mínimo válido na interface reserva permite inspeção", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup.InterfaceIndex = 1;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.ActiveStateRequiresInspection,
        result.Action);

    AssertEqual(false, result.State is null);
});

    runTest("InterfaceIndex no máximo representável na interface principal permite inspeção", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Primary.InterfaceIndex = int.MaxValue;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.ActiveStateRequiresInspection,
        result.Action);

    AssertEqual(false, result.State is null);
});

    runTest("InterfaceIndex no valor máximo representável na interface reserva permite inspeção", () =>
{
    var state = CreateState(FailoverOperationStatus.Active);
    state.Backup.InterfaceIndex = int.MaxValue;

    var result = Analyze(
        LoadResult(true, true, state),
        LoadResult(false, false));

    AssertEqual(
        FailoverRecoveryAction.ActiveStateRequiresInspection,
        result.Action);

    AssertEqual(false, result.State is null);
});

    }

    private static void AssertInterrupted(
        FailoverOperationStatus status)
    {   
        var result = Analyze(
            LoadResult(true, true, CreateState(status)),
            LoadResult(false, false));

        AssertEqual(
            FailoverRecoveryAction.InterruptedOperationRequiresInspection,
            result.Action);
    }

    private static FailoverRecoveryAssessment Analyze(
        FailoverStateLoadResult primary,
        FailoverStateLoadResult backup)
    {
        return FailoverRecoveryAnalyzer.Analyze(primary, backup);
    }

    private static FailoverStateLoadResult LoadResult(
        bool exists,
        bool valid,
        FailoverState? state = null)
    {
        return new FailoverStateLoadResult
        {
            Exists = exists,
            IsValid = valid,
            State = state,
            Message = "Resultado simulado."
        };
    }

    private static FailoverState CreateState(
        FailoverOperationStatus status)
    {
        return new FailoverState
        {
            Version = 1,
            OperationId = Guid.NewGuid(),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            Status = status,
            IntendedActiveAdapterId = "PRIMARY-TEST",

            Primary = new FailoverInterfaceState
            {
                AdapterId = "PRIMARY-TEST",
                InterfaceAlias = "Ethernet Teste",
                InterfaceIndex = 12,
                Gateway = "192.168.1.1",
                OriginalInterfaceMetric = 5,
                OriginalAutomaticMetric = "Disabled",
                AppliedInterfaceMetric = 5
            },

            Backup = new FailoverInterfaceState
            {
                AdapterId = "BACKUP-TEST",
                InterfaceAlias = "USB Teste",
                InterfaceIndex = 19,
                Gateway = "10.88.167.1",
                OriginalInterfaceMetric = 75,
                OriginalAutomaticMetric = "Disabled",
                AppliedInterfaceMetric = 500
            }
        };
    }

    private static void AssertEqual<T>(
        T expected,
        T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                $"Esperado: {expected}; recebido: {actual}.");
        }
    }
}

