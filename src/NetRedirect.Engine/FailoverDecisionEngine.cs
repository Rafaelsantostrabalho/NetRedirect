
namespace NetRedirect.Engine;

public sealed class FailoverDecisionEngine
{
    private const int RequiredFailures = 2;
    private const int RequiredSuccesses = 3;
    private const int RequiredDegradedSamples = 2;

    private int _primaryFailures;
    private int _primarySuccesses;
    private int _primaryDegradedSamples;

    private int _backupFailures;
    private bool _hasReceivedFirstSample;

    public string? ActiveAdapterId { get; private set; }

    public string Status { get; private set; } =
        "Aguardando primeiro teste.";

    public void Update(
        NetworkAdapterInfo primary,
        NetworkHealthResult primaryHealth,
        NetworkAdapterInfo backup,
        NetworkHealthResult backupHealth)
    {
        bool firstSample = !_hasReceivedFirstSample;
        _hasReceivedFirstSample = true;

        bool primaryHealthy =
            primaryHealth.IsOnline &&
            !primaryHealth.IsDegraded &&
            primaryHealth.Quality == "Boa";

        bool backupHealthy =
            backupHealth.IsOnline &&
            !backupHealth.IsDegraded &&
            backupHealth.Quality == "Boa";

        // Atualiza estado da conexão principal.
        if (!primaryHealth.IsOnline)
        {
            _primaryFailures++;
            _primarySuccesses = 0;
            _primaryDegradedSamples = 0;
        }
        else if (primaryHealthy)
        {
            _primaryFailures = 0;
            _primarySuccesses++;
            _primaryDegradedSamples = 0;
        }
        else
        {
            _primaryFailures = 0;
            _primarySuccesses = 0;
            _primaryDegradedSamples++;
        }

        // Atualiza estado da conexão reserva.
        if (backupHealthy)
        {
            _backupFailures = 0;
        }
        else
        {
            _backupFailures++;
        }

        // Na inicialização, prioriza a principal se estiver saudável.
        if (firstSample && primaryHealthy)
        {
            ActiveAdapterId = primary.Id;
        }

        // Se não houver conexão ativa, tenta recuperar a principal.
        if (ActiveAdapterId is null &&
            _primarySuccesses >= RequiredSuccesses)
        {
            ActiveAdapterId = primary.Id;
        }

        // Se a principal iniciar degradada, aguarda duas amostras
// e utiliza a reserva caso ela esteja saudável.
        if (ActiveAdapterId is null &&
            _primaryDegradedSamples >= RequiredDegradedSamples &&
                 backupHealthy)
{
    ActiveAdapterId = backup.Id;
}

        // Falhas completas na principal.
        if (ActiveAdapterId == primary.Id &&
            _primaryFailures >= RequiredFailures)
        {
            ActiveAdapterId = backupHealthy
                ? backup.Id
                : null;
        }

        // Degradação persistente na principal.
        if (ActiveAdapterId == primary.Id &&
            _primaryDegradedSamples >= RequiredDegradedSamples)
        {
            ActiveAdapterId = backupHealthy
                ? backup.Id
                : primary.Id;
        }

        // Retorna à principal somente após três amostras saudáveis.
        if (ActiveAdapterId == backup.Id &&
            _primarySuccesses >= RequiredSuccesses)
        {
            ActiveAdapterId = primary.Id;
        }

        // Se a reserva falhar repetidamente e a principal estiver ruim,
        // não mantém uma rota reserva indisponível.
        if (ActiveAdapterId == backup.Id &&
            _backupFailures >= RequiredFailures &&
            !primaryHealthy)
        {
            ActiveAdapterId = null;
        }

        // Se ambas estiverem indisponíveis, aguarda recuperação.
        if (ActiveAdapterId is null &&
            _primaryFailures >= RequiredFailures &&
            backupHealthy)
        {
            ActiveAdapterId = backup.Id;
        }

        UpdateStatus(primary, primaryHealth, backup, backupHealth);
    }

    private void UpdateStatus(
        NetworkAdapterInfo primary,
        NetworkHealthResult primaryHealth,
        NetworkAdapterInfo backup,
        NetworkHealthResult backupHealth)
    {
        if (ActiveAdapterId == primary.Id)
        {
            if (primaryHealth.IsDegraded)
            {
                Status =
                    $"Conexão principal ativa, mas degradada: {primary.Name}";
            }
            else if (!primaryHealth.IsOnline)
            {
                Status =
                    $"Principal indisponível. Reserva não assumiu: {primary.Name}";
            }
            else
            {
                Status =
                    $"Conexão principal ativa: {primary.Name}";
            }
        }
        else if (ActiveAdapterId == backup.Id)
        {
            Status =
                $"Conexão reserva ativa: {backup.Name}";
        }
        else
        {
            Status = "Sem conexão disponível.";
        }
    }
}
