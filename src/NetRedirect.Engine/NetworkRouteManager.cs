
using System.Diagnostics;
using System.Text.Json;

namespace NetRedirect.Engine;

public sealed class DefaultRouteInfo
{
    public int InterfaceIndex { get; set; }
    public string InterfaceAlias { get; set; } = string.Empty;
    public string NextHop { get; set; } = string.Empty;
    public int RouteMetric { get; set; }
    public int InterfaceMetric { get; set; }
    public int EffectiveMetric { get; set; }
    public string AutomaticMetric { get; set; } = "Disabled";
    public string State { get; set; } = string.Empty;
}

public sealed class RouteMetricChange
{
    public int InterfaceIndex { get; set; }
    public string InterfaceAlias { get; set; } = string.Empty;

    public int CurrentMetric { get; set; }
    public int DesiredMetric { get; set; }

    public string CurrentAutomaticMetric { get; set; } = "Disabled";
    public string DesiredAutomaticMetric { get; set; } = "Disabled";

    public string Command =>
        $"Set-NetIPInterface -InterfaceIndex {InterfaceIndex} " +
        $"-AddressFamily IPv4 -InterfaceMetric {DesiredMetric}";
}

public sealed class RouteSwitchPlan
{
    public bool IsValid { get; set; }
    public string Message { get; set; } = string.Empty;
    public string TargetAdapterName { get; set; } = string.Empty;
    public string TargetInterfaceAlias { get; set; } = string.Empty;
    public List<RouteMetricChange> Changes { get; set; } = [];
}

public static class NetworkRouteManager
{
    // Métricas suficientemente separadas para evitar empates
    // com as métricas de rota observadas neste computador.
    private const int ActiveMetric = 5;
    private const int StandbyMetric = 500;

    private sealed class InterfaceMetricInfo
    {
        public int InterfaceIndex { get; set; }
        public string InterfaceAlias { get; set; } = string.Empty;
        public int InterfaceMetric { get; set; }
        public string AutomaticMetric { get; set; } = "Disabled";
    }

    public static async Task<bool> IsPlanAppliedAsync(
    RouteSwitchPlan plan)
{
    if (!plan.IsValid || plan.Changes.Count == 0)
        return false;

    var interfaces = await GetInterfaceSettingsAsync();

    foreach (var change in plan.Changes)
    {
        var current = FindInterface(
            interfaces,
            change.InterfaceAlias);

        if (current is null ||
            current.InterfaceIndex != change.InterfaceIndex)
        {
            return false;
        }

        if (current.AutomaticMetric !=
            change.DesiredAutomaticMetric)
        {
            return false;
        }

        if (change.DesiredAutomaticMetric != "Enabled" &&
            current.InterfaceMetric != change.DesiredMetric)
        {
            return false;
        }
    }

    return true;
}

    public static async Task<IReadOnlyList<DefaultRouteInfo>>
        GetDefaultRoutesAsync()
    {
        const string script = """
            $routes = @(
                Get-NetRoute -AddressFamily IPv4 `
                    -DestinationPrefix '0.0.0.0/0' |
                ForEach-Object {
                    $route = $_

                    $interface = Get-NetIPInterface `
                        -AddressFamily IPv4 `
                        -InterfaceIndex $route.InterfaceIndex

                    [PSCustomObject]@{
                        InterfaceIndex = $route.InterfaceIndex
                        InterfaceAlias = $route.InterfaceAlias
                        NextHop = $route.NextHop
                        RouteMetric = $route.RouteMetric
                        InterfaceMetric = $interface.InterfaceMetric
                        AutomaticMetric = $interface.AutomaticMetric.ToString()
                        EffectiveMetric = (
                            $route.RouteMetric +
                            $interface.InterfaceMetric
                        )
                        State = $route.State.ToString()
                    }
                }
            )

            ConvertTo-Json -InputObject $routes -Compress
            """;

        var output = await RunPowerShellOutputAsync(script);

        if (string.IsNullOrWhiteSpace(output))
            return [];

        return JsonSerializer.Deserialize<List<DefaultRouteInfo>>(
            output,
            new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? [];
    }

    private static async Task<IReadOnlyList<InterfaceMetricInfo>>
        GetInterfaceSettingsAsync()
    {
        const string script = """
            $interfaces = @(
                Get-NetIPInterface -AddressFamily IPv4 |
                ForEach-Object {
                    [PSCustomObject]@{
                        InterfaceIndex = $_.InterfaceIndex
                        InterfaceAlias = $_.InterfaceAlias
                        InterfaceMetric = $_.InterfaceMetric
                        AutomaticMetric = $_.AutomaticMetric.ToString()
                    }
                }
            )

            ConvertTo-Json -InputObject $interfaces -Compress
            """;

        var output = await RunPowerShellOutputAsync(script);

        if (string.IsNullOrWhiteSpace(output))
            return [];

        return JsonSerializer.Deserialize<List<InterfaceMetricInfo>>(
            output,
            new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? [];
    }

    public static async Task<string> GetPreferredConnectionAsync()
    {
        var routes = await GetDefaultRoutesAsync();

        var preferred = routes
            .Where(route => route.State == "Alive")
            .OrderBy(route => route.EffectiveMetric)
            .FirstOrDefault();

        return preferred is null
            ? "Nenhuma rota padrão disponível."
            : $"Conexão preferida: {preferred.InterfaceAlias} " +
              $"(métrica efetiva: {preferred.EffectiveMetric})";
    }

    public static async Task<RouteSwitchPlan> CreateSwitchPlanAsync(
        NetworkAdapterInfo primary,
        NetworkAdapterInfo backup,
        NetworkAdapterInfo target)
    {
        var plan = new RouteSwitchPlan
        {
            TargetAdapterName = target.Name,
            TargetInterfaceAlias = target.Name
        };

        if (target.Id != primary.Id && target.Id != backup.Id)
        {
            plan.Message =
                "A interface escolhida não é a principal nem a reserva.";
            return plan;
        }

        if (primary.Name == backup.Name)
        {
            plan.Message =
                "As interfaces principal e reserva são iguais.";
            return plan;
        }

        // Consulta as interfaces diretamente.
        // Não depende de as duas rotas padrão existirem.
        var interfaces = await GetInterfaceSettingsAsync();

        var primaryInterface = FindInterface(interfaces, primary.Name);
        var backupInterface = FindInterface(interfaces, backup.Name);

        if (primaryInterface is null || backupInterface is null)
        {
            plan.Message =
                "Não foi possível localizar as duas interfaces de rede.";
            return plan;
        }

        // A interface que receberá prioridade precisa ter rota disponível.
        var routes = await GetDefaultRoutesAsync();
        var targetRoute = FindRoute(routes, target.Name);

        if (targetRoute is null || targetRoute.State != "Alive")
        {
            plan.Message =
                $"A rota da interface {target.Name} não está disponível.";
            return plan;
        }

        int primaryDesired;
        int backupDesired;

        if (target.Id == backup.Id)
        {
            primaryDesired = StandbyMetric;
            backupDesired = ActiveMetric;
        }
        else
        {
            primaryDesired = ActiveMetric;
            backupDesired = StandbyMetric;
        }

        // Sempre guarda as duas interfaces no plano.
        // Isso é importante para reconstruir a configuração original.
        plan.Changes.Add(new RouteMetricChange
        {
            InterfaceIndex = primaryInterface.InterfaceIndex,
            InterfaceAlias = primaryInterface.InterfaceAlias,
            CurrentMetric = primaryInterface.InterfaceMetric,
            DesiredMetric = primaryDesired,
            CurrentAutomaticMetric = primaryInterface.AutomaticMetric,
            DesiredAutomaticMetric = "Disabled"
        });

        plan.Changes.Add(new RouteMetricChange
        {
            InterfaceIndex = backupInterface.InterfaceIndex,
            InterfaceAlias = backupInterface.InterfaceAlias,
            CurrentMetric = backupInterface.InterfaceMetric,
            DesiredMetric = backupDesired,
            CurrentAutomaticMetric = backupInterface.AutomaticMetric,
            DesiredAutomaticMetric = "Disabled"
        });

        // Primeiro configura a interface que ficará em reserva.
        plan.Changes = plan.Changes
            .OrderByDescending(change => change.DesiredMetric)
            .ToList();

        plan.IsValid = true;
        plan.Message =
            "Plano calculado. Nenhuma alteração foi executada.";

        return plan;
    }

    public static RouteSwitchPlan CreateSimulatedRecoveryPlan(
        NetworkAdapterInfo primary,
        NetworkAdapterInfo backup,
        RouteSwitchPlan previousPlan)
    {
        var plan = new RouteSwitchPlan
        {
            TargetAdapterName = primary.Name,
            TargetInterfaceAlias = primary.Name
        };

        if (!previousPlan.IsValid || previousPlan.Changes.Count == 0)
        {
            plan.Message =
                "O plano anterior não contém alterações para restaurar.";
            return plan;
        }

        var primaryChange = previousPlan.Changes
            .FirstOrDefault(change =>
                string.Equals(
                    change.InterfaceAlias,
                    primary.Name,
                    StringComparison.OrdinalIgnoreCase));

        var backupChange = previousPlan.Changes
            .FirstOrDefault(change =>
                string.Equals(
                    change.InterfaceAlias,
                    backup.Name,
                    StringComparison.OrdinalIgnoreCase));

        if (primaryChange is null || backupChange is null)
        {
            plan.Message =
                "Não foi possível reconstruir as configurações originais.";
            return plan;
        }

        // Restaura primeiro a reserva e depois a principal.
        plan.Changes.Add(new RouteMetricChange
        {
            InterfaceIndex = backupChange.InterfaceIndex,
            InterfaceAlias = backupChange.InterfaceAlias,
            CurrentMetric = backupChange.DesiredMetric,
            DesiredMetric = backupChange.CurrentMetric,
            CurrentAutomaticMetric = backupChange.DesiredAutomaticMetric,
            DesiredAutomaticMetric = backupChange.CurrentAutomaticMetric
        });

        plan.Changes.Add(new RouteMetricChange
        {
            InterfaceIndex = primaryChange.InterfaceIndex,
            InterfaceAlias = primaryChange.InterfaceAlias,
            CurrentMetric = primaryChange.DesiredMetric,
            DesiredMetric = primaryChange.CurrentMetric,
            CurrentAutomaticMetric = primaryChange.DesiredAutomaticMetric,
            DesiredAutomaticMetric = primaryChange.CurrentAutomaticMetric
        });

        plan.Changes = plan.Changes
            .OrderByDescending(change => change.DesiredMetric)
            .ToList();

        plan.IsValid = true;
        plan.Message =
            "Plano de recuperação calculado. Nenhuma alteração executada.";

        return plan;
    }
     
     public static async Task<string> ExecuteFailoverAsync(
    NetworkAdapterInfo backup,
    RouteSwitchPlan originalPlan,
    bool confirmed)
{
    if (!confirmed)
        return "Operação cancelada: falta de confirmação.";

    if (!originalPlan.IsValid ||
        originalPlan.Changes.Count == 0)
    {
        return "Failover bloqueado: plano original inválido.";
    }

    if (!string.Equals(
        originalPlan.TargetInterfaceAlias,
        backup.Name,
        StringComparison.OrdinalIgnoreCase))
    {
        return "Failover bloqueado: o plano não aponta para a interface reserva.";
    }

    var backupHealth =
        await NetworkHealthChecker.CheckAsync(backup);

    if (!backupHealth.IsOnline)
    {
        return "Failover bloqueado: a conexão reserva não possui " +
               "conectividade com a internet.";
    }

    return await ExecutePlanAsync(originalPlan, confirmed);
}
    public static async Task<string> ExecuteSwitchAsync(
        NetworkAdapterInfo primary,
        NetworkAdapterInfo backup,
        NetworkAdapterInfo target,
        bool confirmed)
    {
        if (target.Id != backup.Id)
        {
            return "Este método executa o failover para a Samsung. " +
                   "Para retorno, utilize ExecuteRecoveryAsync.";
        }

        if (!confirmed)
            return "Operação cancelada: falta de confirmação.";

        var backupHealth =
            await NetworkHealthChecker.CheckAsync(backup);

        if (!backupHealth.IsOnline)
        {
            return "Failover bloqueado: a conexão Samsung não possui " +
                   "conectividade com a internet.";
        }

        var plan = await CreateSwitchPlanAsync(
            primary,
            backup,
            backup);

        return await ExecutePlanAsync(plan, confirmed);
    }

    public static async Task<string> ExecuteRecoveryAsync(
        NetworkAdapterInfo primary,
        NetworkAdapterInfo backup,
        RouteSwitchPlan previousPlan,
        bool confirmed)
    {
        if (!confirmed)
            return "Operação cancelada: falta de confirmação.";

        var primaryHealth =
            await NetworkHealthChecker.CheckAsync(primary);

        if (!primaryHealth.IsOnline)
        {
            return "Retorno bloqueado: a Ethernet principal não possui " +
                   "conectividade com a internet.";
        }

        var plan = CreateSimulatedRecoveryPlan(
            primary,
            backup,
            previousPlan);

        return await ExecutePlanAsync(plan, confirmed);
    }

    private static async Task<string> ExecutePlanAsync(
        RouteSwitchPlan plan,
        bool confirmed)
    {
        if (!confirmed)
            return "Operação cancelada: falta de confirmação.";

        if (!plan.IsValid)
            return plan.Message;

        if (plan.Changes.Count == 0)
            return plan.Message;

        // Confirma que a rota do destino está disponível.
        var currentRoutes = await GetDefaultRoutesAsync();

        var targetRoute = FindRoute(
            currentRoutes,
            plan.TargetInterfaceAlias);

        if (targetRoute is null || targetRoute.State != "Alive")
        {
            return $"A rota de destino {plan.TargetInterfaceAlias} " +
                   "não está disponível.";
        }

        // Valida as interfaces sem exigir que suas rotas existam.
        var currentInterfaces = await GetInterfaceSettingsAsync();

        foreach (var change in plan.Changes)
        {
            var current = FindInterface(
                currentInterfaces,
                change.InterfaceAlias);

            if (current is null ||
                current.InterfaceIndex != change.InterfaceIndex)
            {
                return $"Interface indisponível ou índice alterado: " +
                       $"{change.InterfaceAlias}.";
            }

            if (current.InterfaceMetric != change.CurrentMetric ||
                current.AutomaticMetric != change.CurrentAutomaticMetric)
            {
                return
                    $"As configurações de {change.InterfaceAlias} " +
                    "mudaram desde a criação do plano. " +
                    "Crie um novo plano antes de continuar.";
            }
        }

        var script = BuildMetricScript(plan.Changes, false);
        var result = await RunPowerShellAsync(script);

        if (result.ExitCode != 0)
        {
            var rollbackScript = BuildMetricScript(plan.Changes, true);
            var rollback = await RunPowerShellAsync(rollbackScript);

            return rollback.ExitCode == 0
                ? "Falha ao alterar as métricas. Foi executada uma " +
                  "tentativa de restauração. " +
                  $"Detalhes: {result.Error}"
                : "Falha na alteração e na tentativa de restauração. " +
                  $"Erro original: {result.Error} " +
                  $"Erro na restauração: {rollback.Error}";
        }

        // Verifica as métricas diretamente nas interfaces.
        var updatedInterfaces = await GetInterfaceSettingsAsync();

        bool interfacesVerified = plan.Changes.All(change =>
        {
            var current = FindInterface(
                updatedInterfaces,
                change.InterfaceAlias);

            if (current is null ||
                current.InterfaceIndex != change.InterfaceIndex)
                return false;

            bool automaticMatches =
                current.AutomaticMetric == change.DesiredAutomaticMetric;

            bool metricMatches =
                change.DesiredAutomaticMetric == "Enabled" ||
                current.InterfaceMetric == change.DesiredMetric;

            return automaticMatches && metricMatches;
        });

        // Verifica se a rota de destino continua disponível
        // e possui prioridade sobre a outra interface monitorada.
        var updatedRoutes = await GetDefaultRoutesAsync();

        var updatedTargetRoute = FindRoute(
            updatedRoutes,
            plan.TargetInterfaceAlias);

        bool routeVerified =
            updatedTargetRoute is not null &&
            updatedTargetRoute.State == "Alive";

        var otherChange = plan.Changes.FirstOrDefault(change =>
            !string.Equals(
                change.InterfaceAlias,
                plan.TargetInterfaceAlias,
                StringComparison.OrdinalIgnoreCase));

        if (routeVerified && otherChange is not null)
        {
            var otherRoute = FindRoute(
                updatedRoutes,
                otherChange.InterfaceAlias);

            if (otherRoute is not null &&
                otherRoute.State == "Alive" &&
                updatedTargetRoute!.EffectiveMetric >=
                otherRoute.EffectiveMetric)
            {
                routeVerified = false;
            }
        }

        if (!interfacesVerified || !routeVerified)
        {
            var rollbackScript = BuildMetricScript(plan.Changes, true);
            var rollback = await RunPowerShellAsync(rollbackScript);

            return rollback.ExitCode == 0
                ? "A verificação das métricas ou da rota falhou. " +
                  "Foi executada uma tentativa de restauração."
                : "A verificação falhou e a restauração também apresentou " +
                  $"erro: {rollback.Error}";
        }

        return $"Prioridade alterada e verificada: {plan.TargetAdapterName}.";
    }

    private static string BuildMetricScript(
        IReadOnlyList<RouteMetricChange> changes,
        bool restore)
    {
        var commands = new List<string>();

        foreach (var change in changes)
        {
            int metric = restore
                ? change.CurrentMetric
                : change.DesiredMetric;

            string automaticMetric = restore
                ? change.CurrentAutomaticMetric
                : change.DesiredAutomaticMetric;

            string safeAlias = change.InterfaceAlias.Replace("'", "''");

            commands.Add(
                $"$adapter = Get-NetIPInterface " +
                $"-InterfaceIndex {change.InterfaceIndex} " +
                "-AddressFamily IPv4 -ErrorAction Stop");

            commands.Add(
                $"if ($adapter.InterfaceAlias -ne '{safeAlias}') " +
                "{ throw 'A interface mudou ou o índice foi reutilizado.' }");

            commands.Add(
                $"Set-NetIPInterface " +
                $"-InterfaceIndex {change.InterfaceIndex} " +
                "-AddressFamily IPv4 " +
                $"-InterfaceMetric {metric} " +
                "-ErrorAction Stop");

            // Não enviar AutomaticMetric Disabled explicitamente:
            // em alguns adaptadores RNDIS isso retorna erro 87.
            if (automaticMetric == "Enabled")
            {
                commands.Add(
                    $"Set-NetIPInterface " +
                    $"-InterfaceIndex {change.InterfaceIndex} " +
                    "-AddressFamily IPv4 " +
                    "-AutomaticMetric Enabled " +
                    "-ErrorAction Stop");
            }
        }

        var commandList = string.Join(
            Environment.NewLine,
            commands);

        return $$"""
            $identity = [Security.Principal.WindowsIdentity]::GetCurrent()

            $principal = New-Object `
                Security.Principal.WindowsPrincipal($identity)

            if (-not $principal.IsInRole(
                [Security.Principal.WindowsBuiltInRole]::Administrator)) {
                Write-Error "Execute o programa como administrador."
                exit 10
            }

            $ErrorActionPreference = "Stop"

            try {
                {{commandList}}
            }
            catch {
                Write-Error $_
                exit 1
            }
            """;
    }

    private static InterfaceMetricInfo? FindInterface(
        IReadOnlyList<InterfaceMetricInfo> interfaces,
        string alias)
    {
        return interfaces.FirstOrDefault(item =>
            string.Equals(
                item.InterfaceAlias,
                alias,
                StringComparison.OrdinalIgnoreCase));
    }

    private static DefaultRouteInfo? FindRoute(
        IReadOnlyList<DefaultRouteInfo> routes,
        string alias)
    {
        return routes.FirstOrDefault(route =>
            string.Equals(
                route.InterfaceAlias,
                alias,
                StringComparison.OrdinalIgnoreCase) &&
            route.State == "Alive");
    }

    private static async Task<string> RunPowerShellOutputAsync(
        string script)
    {
        var result = await RunPowerShellAsync(script);

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Erro ao consultar configurações de rede: {result.Error}");
        }

        return result.Output;
    }

    private static async Task<(int ExitCode, string Output, string Error)>
        RunPowerShellAsync(string script)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-Command");
        startInfo.ArgumentList.Add(script);

        using var process = new Process
        {
            StartInfo = startInfo
        };

        process.Start();

        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();

        await process.WaitForExitAsync();

        return (
            process.ExitCode,
            await outputTask,
            await errorTask
        );
    }
}
