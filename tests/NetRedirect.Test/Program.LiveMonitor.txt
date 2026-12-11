
using NetRedirect.Engine;

static async Task<string?> GetPreferredAdapterIdAsync(
    NetworkAdapterInfo primary,
    NetworkAdapterInfo backup)
{
    var routes = await NetworkRouteManager.GetDefaultRoutesAsync();

    var preferred = routes
        .Where(route => route.State == "Alive")
        .OrderBy(route => route.EffectiveMetric)
        .FirstOrDefault();

    if (preferred is null)
        return null;

    if (string.Equals(
        preferred.InterfaceAlias,
        primary.Name,
        StringComparison.OrdinalIgnoreCase))
        return primary.Id;

    if (string.Equals(
        preferred.InterfaceAlias,
        backup.Name,
        StringComparison.OrdinalIgnoreCase))
        return backup.Id;

    return null;
}

static void ShowHealth(
    string name,
    NetworkHealthResult health)
{
    string status = health.IsOnline ? "ONLINE" : "OFFLINE";

    Console.WriteLine(
        $"{name}: {status} | Qualidade: {health.Quality}");

    Console.WriteLine(
        $"  Latência média: {health.ResponseTimeMs} ms");

    Console.WriteLine(
        $"  Testes: {health.SuccessfulTests}/{health.TotalTests} " +
        $"sucessos | {health.FailedTests} falhas");

    Console.WriteLine(
        $"  Falhas: {health.FailureRatePercent:F1}%");

    Console.WriteLine(
        $"  Destinos: {health.TestedAddress}");

    string state = !health.IsOnline
    ? "OFFLINE"
    : health.IsDegraded
        ? "DEGRADADO"
        : "NORMAL";

Console.WriteLine($"  Estado: {state}");

    Console.WriteLine(
        $"  Detalhes: {health.Message}");
}

static string GetAdapterName(
    string? adapterId,
    NetworkAdapterInfo primary,
    NetworkAdapterInfo backup)
{
    if (adapterId == primary.Id)
        return primary.Name;

    if (adapterId == backup.Id)
        return backup.Name;

    return "Nenhuma rota identificada";
}

Console.WriteLine("=== NETREDIRECT - FAILOVER AUTOMÁTICO ===");
Console.WriteLine("Monitoramento contínuo das conexões.");
Console.WriteLine("Intervalo entre verificações: 3 segundos.");
Console.WriteLine("Pressione CTRL+C para encerrar.");
Console.WriteLine();

var adapters = NetworkAdapterInfo.GetAdapters();

var primary = adapters.FirstOrDefault(
    adapter => adapter.Category == "Ethernet");

var backup = adapters.FirstOrDefault(
    adapter => adapter.Category == "Samsung USB");

if (primary is null || backup is null)
{
    Console.WriteLine(
        "Não foi possível localizar as duas conexões.");

    return;
}

Console.WriteLine("=== INTERFACES ===");
Console.WriteLine($"Principal: {primary.Name}");
Console.WriteLine($"Gateway: {primary.Gateway}");
Console.WriteLine($"Reserva: {backup.Name}");
Console.WriteLine($"Gateway: {backup.Gateway}");
Console.WriteLine();

var initialPreferredId =
    await GetPreferredAdapterIdAsync(primary, backup);

if (initialPreferredId != primary.Id)
{
    Console.WriteLine(
        "Inicialização bloqueada: a Ethernet não é a conexão prioritária.");

    Console.WriteLine(
        "Confira as métricas antes de iniciar o monitoramento.");

    return;
}

RouteSwitchPlan? originalPlan = null;

try
{
    var plan = await NetworkRouteManager.CreateSwitchPlanAsync(
        primary,
        backup,
        backup);

    if (plan.IsValid && plan.Changes.Count > 0)
    {
        originalPlan = plan;
        Console.WriteLine("Configurações originais capturadas.");
    }
    else
    {
        Console.WriteLine(
            $"Aviso: não foi possível capturar o plano original: {plan.Message}");
    }
}
catch (Exception ex)
{
    Console.WriteLine(
        $"Aviso ao capturar configurações: {ex.Message}");
}

Console.WriteLine();

var decisionEngine = new FailoverDecisionEngine();

while (true)
{
    try
    {
        Console.WriteLine();
        Console.WriteLine(
            $"=== DIAGNÓSTICO {DateTime.Now:HH:mm:ss} ===");

        var primaryHealth =
    await NetworkHealthChecker.CheckAsync(primary);

var backupHealth =
    await NetworkHealthChecker.CheckAsync(backup);

        ShowHealth(primary.Name, primaryHealth);
        ShowHealth(backup.Name, backupHealth);

        // A decisão ainda utiliza a lógica anterior:
        // falhas e recuperações consecutivas de conectividade.
        decisionEngine.Update(
            primary,
            primaryHealth,
            backup,
            backupHealth);

        Console.WriteLine();
        Console.WriteLine($"DECISÃO: {decisionEngine.Status}");

        var desiredAdapterId =
            decisionEngine.ActiveAdapterId;

        var actualAdapterId =
            await GetPreferredAdapterIdAsync(primary, backup);

        Console.WriteLine(
            $"Rota preferida pelo Windows: " +
            GetAdapterName(actualAdapterId, primary, backup));

        if (desiredAdapterId is null)
        {
            Console.WriteLine(
                "Aguardando uma conexão disponível.");

            Console.WriteLine(
                "Nenhuma alteração de rota será executada.");
        }
        else if (desiredAdapterId == backup.Id)
        {
            Console.WriteLine();

            if (originalPlan is null ||
                !originalPlan.IsValid ||
                originalPlan.Changes.Count == 0)
            {
                Console.WriteLine(
                    "Tentando capturar as configurações originais...");

                var newPlan =
                    await NetworkRouteManager.CreateSwitchPlanAsync(
                        primary,
                        backup,
                        backup);

                if (newPlan.IsValid &&
                    newPlan.Changes.Count > 0)
                {
                    originalPlan = newPlan;
                    Console.WriteLine("Configurações originais capturadas.");
                }
                else
                {
                    Console.WriteLine(
                        $"Não foi possível capturar o plano: {newPlan.Message}");
                }
            }

            if (originalPlan is null ||
                !originalPlan.IsValid ||
                originalPlan.Changes.Count == 0)
            {
                Console.WriteLine(
                    "Failover bloqueado: não há plano seguro disponível.");
            }
            else
            {
                bool failoverApplied =
                    await NetworkRouteManager.IsPlanAppliedAsync(
                        originalPlan);

                if (failoverApplied)
                {
                    Console.WriteLine(
                        "Failover já aplicado. Nenhuma alteração necessária.");
                }
                else
                {
                    Console.WriteLine("=== EXECUTANDO FAILOVER ===");

                    var result =
    await NetworkRouteManager.ExecuteFailoverAsync(
        backup,
        originalPlan,
        confirmed: true);

                    Console.WriteLine(result);
                }
            }
        }
        else if (desiredAdapterId == primary.Id)
        {
            Console.WriteLine();

            if (originalPlan is null ||
                !originalPlan.IsValid ||
                originalPlan.Changes.Count == 0)
            {
                Console.WriteLine(
                    "Retorno bloqueado: o plano original não está disponível.");
            }
            else
            {
                var recoveryPlan =
                    NetworkRouteManager.CreateSimulatedRecoveryPlan(
                        primary,
                        backup,
                        originalPlan);

                bool recoveryApplied =
                    await NetworkRouteManager.IsPlanAppliedAsync(
                        recoveryPlan);

                if (recoveryApplied)
                {
                    Console.WriteLine(
                        "Configurações originais já restauradas. " +
                        "Nenhuma alteração necessária.");
                }
                else
                {
                    Console.WriteLine(
                        "=== RESTAURANDO CONEXÃO PRINCIPAL ===");

                    var result =
                        await NetworkRouteManager.ExecuteRecoveryAsync(
                            primary,
                            backup,
                            originalPlan,
                            confirmed: true);

                    Console.WriteLine(result);
                }
            }
        }

        Console.WriteLine();
        Console.WriteLine("=== ESTADO ATUAL DAS ROTAS ===");

        var routes =
            await NetworkRouteManager.GetDefaultRoutesAsync();

        foreach (var route in routes)
        {
            Console.WriteLine(
                $"{route.InterfaceAlias}: " +
                $"métrica efetiva {route.EffectiveMetric}, " +
                $"estado {route.State}");
        }

        Console.WriteLine(
            await NetworkRouteManager.GetPreferredConnectionAsync());
    }
    catch (Exception ex)
    {
        Console.WriteLine();
        Console.WriteLine(
            $"ERRO NO MONITORAMENTO: {ex.Message}");

        Console.WriteLine(
            "O programa continuará tentando na próxima verificação.");
    }

    await Task.Delay(TimeSpan.FromSeconds(3));
}
