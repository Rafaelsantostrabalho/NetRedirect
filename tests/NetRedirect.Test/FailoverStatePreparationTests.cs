using NetRedirect.Engine;

internal static class FailoverStatePreparationTests
{
    public static void Run(Action<string, Action> runTest)
    {
        runTest("Plano válido prepara estado Preparing", () =>
        {
            var (primary, backup, plan) = CreateScenario();

            bool success = FailoverStatePreparation.TryCreate(
                plan, primary, backup, out var state, out _);

            Assert(success, "O plano válido deveria ser aceito.");
            Assert(state is not null, "O estado deveria ser criado.");

            AssertEqual(
                FailoverOperationStatus.Preparing,
                state!.Status);

            AssertEqual(
                backup.Id,
                state.IntendedActiveAdapterId);
        });

        runTest("Preparação preserva métricas originais", () =>
        {
            var (primary, backup, plan) = CreateScenario();

            bool success = FailoverStatePreparation.TryCreate(
                plan, primary, backup, out var state, out _);

            Assert(success, "A preparação deveria ser aceita.");

            AssertEqual(
                5,
                state!.Primary!.OriginalInterfaceMetric);

            AssertEqual(
                75,
                state.Backup!.OriginalInterfaceMetric);

            AssertEqual(
                5,
                state.Backup.AppliedInterfaceMetric);
        });

        runTest("Preparação preserva AutomaticMetric original", () =>
        {
            var (primary, backup, plan) = CreateScenario();

            plan.Changes[0].CurrentAutomaticMetric = "Enabled";

            bool success = FailoverStatePreparation.TryCreate(
                plan, primary, backup, out var state, out _);

            Assert(success, "A configuração válida deveria ser aceita.");

            AssertEqual(
                "Enabled",
                state!.Primary!.OriginalAutomaticMetric);
        });

        runTest("Plano inválido é rejeitado", () =>
        {
            var (primary, backup, plan) = CreateScenario();
            plan.IsValid = false;

            bool success = FailoverStatePreparation.TryCreate(
                plan, primary, backup, out var state, out _);

            Assert(!success, "O plano inválido não deveria ser aceito.");
            Assert(state is null, "Não deveria criar estado.");
        });

        runTest("Destino desconhecido é rejeitado", () =>
        {
            var (primary, backup, plan) = CreateScenario();

            plan.TargetInterfaceAlias = "Interface Desconhecida";

            bool success = FailoverStatePreparation.TryCreate(
                plan, primary, backup, out var state, out _);

            Assert(!success, "O destino desconhecido deveria ser rejeitado.");
            Assert(state is null, "Não deveria criar estado.");
        });

        runTest("Índices de interface duplicados são rejeitados", () =>
        {
            var (primary, backup, plan) = CreateScenario();

            plan.Changes[1].InterfaceIndex =
                plan.Changes[0].InterfaceIndex;

            bool success = FailoverStatePreparation.TryCreate(
                plan, primary, backup, out var state, out _);

            Assert(!success, "Índices duplicados deveriam ser rejeitados.");
            Assert(state is null, "Não deveria criar estado.");
        });

        runTest("Métrica fora do limite é rejeitada", () =>
        {
            var (primary, backup, plan) = CreateScenario();

            plan.Changes[0].CurrentMetric = 0;

            bool success = FailoverStatePreparation.TryCreate(
                plan, primary, backup, out var state, out _);

            Assert(!success, "Métrica inválida deveria ser rejeitada.");
            Assert(state is null, "Não deveria criar estado.");
        });

                runTest("Gateway principal 0.0.0.0 é rejeitado", () =>
        {
            var (primary, backup, plan) = CreateScenario();
            primary = new NetworkAdapterInfo
            {
                Id = primary.Id,
                Name = primary.Name,
                Status = primary.Status,
                IPv4Address = primary.IPv4Address,
                Gateway = "0.0.0.0"
            };

            bool success = FailoverStatePreparation.TryCreate(
                plan, primary, backup, out var state, out _);

            Assert(!success, "Gateway principal inválido deveria ser rejeitado.");
            Assert(state is null, "Não deveria criar estado.");
        });

        runTest("Gateway reserva 0.0.0.0 é rejeitado", () =>
        {
            var (primary, backup, plan) = CreateScenario();
            backup = new NetworkAdapterInfo
            {
                Id = backup.Id,
                Name = backup.Name,
                Status = backup.Status,
                IPv4Address = backup.IPv4Address,
                Gateway = "0.0.0.0"
            };

            bool success = FailoverStatePreparation.TryCreate(
                plan, primary, backup, out var state, out _);

            Assert(!success, "Gateway reserva inválido deveria ser rejeitado.");
            Assert(state is null, "Não deveria criar estado.");
        });

        runTest("Aliases duplicados no plano são rejeitados", () =>
        {
            var (primary, backup, plan) = CreateScenario();

            plan.Changes[1].InterfaceAlias = primary.Name;

            bool success = FailoverStatePreparation.TryCreate(
                plan, primary, backup, out var state, out _);

            Assert(!success, "Aliases duplicados deveriam ser rejeitados.");
            Assert(state is null, "Não deveria criar estado.");
        });

        runTest("Alias com diferença de maiúsculas é reconhecido", () =>
        {
            var (primary, backup, plan) = CreateScenario();

            plan.TargetInterfaceAlias = backup.Name.ToUpperInvariant();
            plan.Changes[1].InterfaceAlias = backup.Name.ToUpperInvariant();

            bool success = FailoverStatePreparation.TryCreate(
                plan, primary, backup, out var state, out _);

            Assert(success, "A comparação de aliases deveria ignorar maiúsculas.");
            Assert(state is not null, "Deveria criar estado.");
        });
    }

    private static (
        NetworkAdapterInfo Primary,
        NetworkAdapterInfo Backup,
        RouteSwitchPlan Plan) CreateScenario()
    {
        var primary = new NetworkAdapterInfo
        {
            Id = "PRIMARY-TEST",
            Name = "Ethernet Teste",
            Status = "Conectado",
            IPv4Address = "192.168.1.10",
            Gateway = "192.168.1.1"
        };

        var backup = new NetworkAdapterInfo
        {
            Id = "BACKUP-TEST",
            Name = "USB Teste",
            Status = "Conectado",
            IPv4Address = "10.88.167.10",
            Gateway = "10.88.167.1"
        };

        var plan = new RouteSwitchPlan
        {
            IsValid = true,
            TargetAdapterName = backup.Name,
            TargetInterfaceAlias = backup.Name,
            Changes =
            [
                new RouteMetricChange
                {
                    InterfaceIndex = 12,
                    InterfaceAlias = primary.Name,
                    CurrentMetric = 5,
                    DesiredMetric = 500,
                    CurrentAutomaticMetric = "Disabled",
                    DesiredAutomaticMetric = "Disabled"
                },
                new RouteMetricChange
                {
                    InterfaceIndex = 19,
                    InterfaceAlias = backup.Name,
                    CurrentMetric = 75,
                    DesiredMetric = 5,
                    CurrentAutomaticMetric = "Disabled",
                    DesiredAutomaticMetric = "Disabled"
                }
            ]
        };

        return (primary, backup, plan);
    }

    private static void Assert(
        bool condition,
        string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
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


