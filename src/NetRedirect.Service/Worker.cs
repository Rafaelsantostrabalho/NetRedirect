
using NetRedirect.Engine;

namespace NetRedirect.Service;

public class Worker(ILogger<Worker> logger) : BackgroundService
{
    private static readonly TimeSpan MonitoringInterval =
        TimeSpan.FromSeconds(10);

    private static readonly TimeSpan HeartbeatInterval =
        TimeSpan.FromMinutes(1);

    private readonly FailoverDecisionEngine _decisionEngine = new();

    private NetRedirectSettings? _settings;

    private string? _lastPrimaryState;
    private string? _lastBackupState;
    private string? _lastRecommendedAdapter;
    private string? _lastConfigurationWarning;
    private string? _lastDecisionAdapterId;
    private bool _routeOperationsBlocked = true;

    private DateTimeOffset _lastHeartbeat = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "NetRedirect Beta iniciado em modo somente leitura.");

        // A configuração é carregada na inicialização do serviço.
        // Reinicie o serviço após alterar os adaptadores na interface.
        _settings = SettingsStore.Load();
        InspectPersistedFailoverState();

        logger.LogInformation(
            "Configuração carregada. Principal: {PrimaryId} | Reserva: {BackupId}",
            _settings.PrimaryAdapterId ?? "Não configurada",
            _settings.BackupAdapterId ?? "Não configurada");

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await RunMonitoringCycleAsync();

                await Task.Delay(
                    MonitoringInterval,
                    stoppingToken);
            }
        }
        catch (OperationCanceledException)
            when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation(
                "Encerramento solicitado.");
        }
        catch (Exception ex)
        {
            logger.LogCritical(
                ex,
                "Erro inesperado no serviço.");

            throw;
        }
        finally
        {
            logger.LogInformation(
                "NetRedirect Beta encerrado.");
        }
    }

    private async Task RunMonitoringCycleAsync()
    {
        if (_settings is null)
        {
            LogConfigurationWarning(
                "Configuração não carregada.");

            return;
        }

        string? primaryId = _settings.PrimaryAdapterId;
        string? backupId = _settings.BackupAdapterId;

        if (string.IsNullOrWhiteSpace(primaryId) ||
            string.IsNullOrWhiteSpace(backupId))
        {
            LogConfigurationWarning(
                "Configure a conexão principal e a conexão reserva na interface.");

            return;
        }

        if (string.Equals(
                primaryId,
                backupId,
                StringComparison.OrdinalIgnoreCase))
        {
            LogConfigurationWarning(
                "Principal e reserva possuem o mesmo identificador.");

            return;
        }

        var adapters = NetworkAdapterInfo.GetAdapters()
            .Where(adapter => adapter.IsSelectable)
            .ToList();

        var primaryMatches = adapters
            .Where(adapter => string.Equals(
                adapter.Id,
                primaryId,
                StringComparison.OrdinalIgnoreCase))
            .ToList();

        var backupMatches = adapters
            .Where(adapter => string.Equals(
                adapter.Id,
                backupId,
                StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (primaryMatches.Count != 1)
        {
            LogConfigurationWarning(
                "A interface principal configurada não está disponível " +
                "ou seu identificador não é único.");

            return;
        }

        if (backupMatches.Count != 1)
        {
            LogConfigurationWarning(
                "A interface reserva configurada não está disponível " +
                "ou seu identificador não é único.");

            return;
        }

        var primary = primaryMatches[0];
        var backup = backupMatches[0];

        if (primary.Id == backup.Id)
        {
            LogConfigurationWarning(
                "As interfaces resolvidas são iguais.");

            return;
        }

        _lastConfigurationWarning = null;

        var healthResults = await Task.WhenAll(
            NetworkHealthChecker.CheckAsync(primary),
            NetworkHealthChecker.CheckAsync(backup));

        var primaryHealth = healthResults[0];
        var backupHealth = healthResults[1];

        LogHealthIfChanged(
            primary,
            primaryHealth,
            "PRINCIPAL",
            ref _lastPrimaryState);

        LogHealthIfChanged(
            backup,
            backupHealth,
            "RESERVA",
            ref _lastBackupState);

        _decisionEngine.Update(
            primary,
            primaryHealth,
            backup,
            backupHealth);
        await PrepareSwitchPlanIfNeededAsync(primary, backup);

        string recommendedAdapter =
            _decisionEngine.ActiveAdapterId == primary.Id
                ? primary.Name
                : _decisionEngine.ActiveAdapterId == backup.Id
                    ? backup.Name
                    : "Nenhum";

        if (_lastRecommendedAdapter != recommendedAdapter)
        {
            logger.LogInformation(
                "Recomendação alterada: {PreviousAdapter} -> {NewAdapter}. " +
                "Motivo: {Status}",
                _lastRecommendedAdapter ?? "Nenhum",
                recommendedAdapter,
                _decisionEngine.Status);

            _lastRecommendedAdapter = recommendedAdapter;
        }

        WriteHeartbeatIfNeeded(
            primary,
            primaryHealth,
            backup,
            backupHealth,
            recommendedAdapter);
    }

    private void LogConfigurationWarning(string message)
    {
        if (_lastConfigurationWarning == message)
            return;

        logger.LogWarning(
            "Monitoramento bloqueado: {Reason}",
            message);

        _lastConfigurationWarning = message;
    }

    private void LogHealthIfChanged(
        NetworkAdapterInfo adapter,
        NetworkHealthResult health,
        string role,
        ref string? previousState)
    {
        string currentState =
            $"{health.IsOnline}|{health.Quality}";

        if (previousState == currentState)
            return;

        logger.LogInformation(
            "[{Role}] Estado alterado: {Adapter} | Online: {Online} | " +
            "Qualidade: {Quality} | Latência: {Latency} ms | " +
            "Sucessos: {Successes}/{Total} | Falhas: {Failures}% | " +
            "Detalhes: {Message}",
            role,
            adapter.Name,
            health.IsOnline,
            health.Quality,
            health.ResponseTimeMs,
            health.SuccessfulTests,
            health.TotalTests,
            health.FailureRatePercent,
            health.Message);

        previousState = currentState;
    }


    private void InspectPersistedFailoverState()
{
    try
    {
        var stateStore = new FailoverStateStore();

        var primaryState = stateStore.Load();
        var backupState = stateStore.LoadBackup();

        var assessment = FailoverRecoveryAnalyzer.Analyze(
            primaryState,
            backupState);

        _routeOperationsBlocked =
            assessment.Action != FailoverRecoveryAction.NoStateFound;

        if (_routeOperationsBlocked)
        {
            logger.LogWarning(
                "Operações de rota bloqueadas pela análise de recuperação. " +
                "Ação: {Action}. Motivo: {Message}",
                assessment.Action,
                assessment.Message);
        }
        else
        {
            logger.LogInformation(
                "Análise de recuperação concluída. " +
                "Nenhum estado anterior pendente foi encontrado.");
        }
    }
    catch (Exception ex)
    {
        _routeOperationsBlocked = true;

        logger.LogError(
            ex,
            "Não foi possível analisar o estado persistido. " +
            "Operações de rota permanecerão bloqueadas.");
    }
}



    private void WriteHeartbeatIfNeeded(
        NetworkAdapterInfo primary,
        NetworkHealthResult primaryHealth,
        NetworkAdapterInfo backup,
        NetworkHealthResult backupHealth,
        string recommendedAdapter)
    {
        var now = DateTimeOffset.Now;

        if (now - _lastHeartbeat < HeartbeatInterval)
            return;

        logger.LogInformation(
            "Resumo periódico | Principal: {Primary} ({PrimaryQuality}) | " +
            "Reserva: {Backup} ({BackupQuality}) | Recomendado: {Recommended} | " +
            "Decisão: {Decision}",
            primary.Name,
            primaryHealth.Quality,
            backup.Name,
            backupHealth.Quality,
            recommendedAdapter,
            _decisionEngine.Status);

        _lastHeartbeat = now;
    }
    private async Task PrepareSwitchPlanIfNeededAsync(
    NetworkAdapterInfo primary,
    NetworkAdapterInfo backup)
{
    string? targetId = _decisionEngine.ActiveAdapterId;

    if (targetId is null)
    {
        _lastDecisionAdapterId = null;
        return;
    }

    bool changed = !string.Equals(
        _lastDecisionAdapterId,
        targetId,
        StringComparison.OrdinalIgnoreCase);

    if (!changed)
        return;

    bool initialPrimary =
        _lastDecisionAdapterId is null &&
        string.Equals(
            targetId,
            primary.Id,
            StringComparison.OrdinalIgnoreCase);

    _lastDecisionAdapterId = targetId;

    // Não é necessário preparar uma troca na inicialização
    // quando a conexão principal já está recomendada.
    if (initialPrimary)
        return;

    if (_routeOperationsBlocked)
    {
        logger.LogWarning(
            "Preparação de troca bloqueada pela análise de recuperação.");

        return;
    }

    NetworkAdapterInfo target;

    if (string.Equals(
        targetId,
        primary.Id,
        StringComparison.OrdinalIgnoreCase))
    {
        target = primary;
    }
    else if (string.Equals(
        targetId,
        backup.Id,
        StringComparison.OrdinalIgnoreCase))
    {
        target = backup;
    }
    else
    {
        logger.LogError(
            "O motor de decisão indicou um adaptador desconhecido.");

        return;
    }

    var plan = await NetworkRouteManager.CreateSwitchPlanAsync(
        primary,
        backup,
        target);

    if (!plan.IsValid)
    {
        logger.LogWarning(
            "Plano de troca inválido: {Message}",
            plan.Message);

        return;
    }

    bool prepared = FailoverStatePreparation.TryCreate(
        plan,
        primary,
        backup,
        out var state,
        out string error);

    if (!prepared || state is null)
    {
        logger.LogWarning(
            "Preparação do estado de failover rejeitada: {Error}",
            error);

        return;
    }

    logger.LogInformation(
        "Plano de failover preparado e validado em memória. " +
        "Destino: {Target} | Operação: {OperationId} | " +
        "Alterações planejadas: {Changes}. " +
        "Nenhuma rota foi modificada.",
        target.Name,
        state.OperationId,
        plan.Changes.Count);
}
}
