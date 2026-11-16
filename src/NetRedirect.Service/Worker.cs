
using NetRedirect.Engine;

namespace NetRedirect.Service;

public class Worker(ILogger<Worker> logger) : BackgroundService
{
    private static readonly TimeSpan MonitoringInterval =
        TimeSpan.FromSeconds(10);

    private static readonly TimeSpan HeartbeatInterval =
        TimeSpan.FromMinutes(1);

    private readonly FailoverDecisionEngine _decisionEngine = new();

    private string? _lastPrimaryState;
    private string? _lastBackupState;
    private string? _lastRecommendedAdapter;

    private DateTimeOffset _lastHeartbeat = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "NetRedirect Beta iniciado em modo somente leitura.");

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
        var adapters = NetworkAdapterInfo.GetAdapters();

        var primary = adapters
            .Where(a => a.Category == "Ethernet")
            .OrderByDescending(a => a.IsConnected)
            .FirstOrDefault();

        var backup = adapters
            .Where(a =>
                a.Category is "Samsung USB" or "USB/RNDIS")
            .OrderByDescending(a => a.IsConnected)
            .FirstOrDefault();

        if (primary is null)
        {
            logger.LogWarning(
                "Conexão principal Ethernet não encontrada.");

            return;
        }

        if (backup is null)
        {
            logger.LogWarning(
                "Conexão reserva USB/RNDIS não encontrada.");

            return;
        }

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

        string recommendedAdapter =
            _decisionEngine.ActiveAdapterId == primary.Id
                ? primary.Name
                : _decisionEngine.ActiveAdapterId == backup.Id
                    ? backup.Name
                    : "Nenhum";

        if (_lastRecommendedAdapter != recommendedAdapter)
        {
            logger.LogInformation(
                "Recomendação alterada: {PreviousAdapter} -> {NewAdapter}. Motivo: {Status}",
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
}

