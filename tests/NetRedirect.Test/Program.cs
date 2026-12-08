using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using NetRedirect.Engine;

if (args.Length > 0 && args[0] == "--store-worker")
{
    return RunStoreWorker(args);
}

if (args.Length > 0 && args[0] == "--abandon-mutex-worker")
{
    return RunAbandonMutexWorker(args);
}

int passed = 0;
int failed = 0;

Console.WriteLine("========================================");
Console.WriteLine(" NETREDIRECT - TESTES DO MOTOR DE DECISÃO");
Console.WriteLine(" MODO SIMULADO - SEM ALTERAÇÃO DE ROTAS");
Console.WriteLine("========================================");
Console.WriteLine();

RunTest("Inicialização com ambas as conexões saudáveis", () =>
{
    var engine = new FailoverDecisionEngine();
    var (primary, backup) = CreateAdapters();

    engine.Update(primary, Healthy(), backup, Healthy());

    AssertEqual(primary.Id, engine.ActiveAdapterId,
        "Deveria selecionar a conexão principal.");
});

RunTest("Uma falha na principal não provoca failover", () =>
{
    var engine = new FailoverDecisionEngine();
    var (primary, backup) = CreateAdapters();

    engine.Update(primary, Healthy(), backup, Healthy());
    engine.Update(primary, Offline(), backup, Healthy());

    AssertEqual(primary.Id, engine.ActiveAdapterId,
        "Uma única falha não deveria provocar troca.");
});

RunTest("Duas falhas na principal provocam failover", () =>
{
    var engine = new FailoverDecisionEngine();
    var (primary, backup) = CreateAdapters();

    engine.Update(primary, Healthy(), backup, Healthy());

    engine.Update(primary, Offline(), backup, Healthy());
    engine.Update(primary, Offline(), backup, Healthy());

    AssertEqual(backup.Id, engine.ActiveAdapterId,
        "Deveria selecionar a conexão reserva.");
});

RunTest("Recuperação exige três amostras saudáveis", () =>
{
    var engine = new FailoverDecisionEngine();
    var (primary, backup) = CreateAdapters();

    engine.Update(primary, Healthy(), backup, Healthy());

    engine.Update(primary, Offline(), backup, Healthy());
    engine.Update(primary, Offline(), backup, Healthy());

    AssertEqual(backup.Id, engine.ActiveAdapterId,
        "Deveria estar usando a reserva.");

    engine.Update(primary, Healthy(), backup, Healthy());

    AssertEqual(backup.Id, engine.ActiveAdapterId,
        "Não deveria retornar após uma amostra.");

    engine.Update(primary, Healthy(), backup, Healthy());

    AssertEqual(backup.Id, engine.ActiveAdapterId,
        "Não deveria retornar após duas amostras.");

    engine.Update(primary, Healthy(), backup, Healthy());

    AssertEqual(primary.Id, engine.ActiveAdapterId,
        "Deveria retornar após três amostras.");
});

RunTest("Duas conexões indisponíveis deixam o motor sem ativo", () =>
{
    var engine = new FailoverDecisionEngine();
    var (primary, backup) = CreateAdapters();

    engine.Update(primary, Offline(), backup, Offline());
    engine.Update(primary, Offline(), backup, Offline());

    AssertEqual<string?>(null, engine.ActiveAdapterId,
        "Não deveria selecionar uma conexão indisponível.");
});

RunTest("Degradação persistente provoca failover", () =>
{
    var engine = new FailoverDecisionEngine();
    var (primary, backup) = CreateAdapters();

    engine.Update(primary, Healthy(), backup, Healthy());

    engine.Update(primary, Degraded(), backup, Healthy());

    AssertEqual(primary.Id, engine.ActiveAdapterId,
        "Uma amostra degradada não deveria provocar troca.");

    engine.Update(primary, Degraded(), backup, Healthy());

    AssertEqual(backup.Id, engine.ActiveAdapterId,
        "Duas amostras degradadas deveriam provocar failover.");
});

RunTest("Principal indisponível desde a inicialização", () =>
{
    var engine = new FailoverDecisionEngine();
    var (primary, backup) = CreateAdapters();

    engine.Update(primary, Offline(), backup, Healthy());

    AssertEqual<string?>(null, engine.ActiveAdapterId,
        "Não deveria trocar após apenas uma falha.");

    engine.Update(primary, Offline(), backup, Healthy());

    AssertEqual(backup.Id, engine.ActiveAdapterId,
        "Deveria selecionar a reserva após duas falhas.");
});

RunTest("Reserva indisponível nunca deve ser selecionada", () =>
{
    var engine = new FailoverDecisionEngine();
    var (primary, backup) = CreateAdapters();

    engine.Update(primary, Offline(), backup, Offline());
    engine.Update(primary, Offline(), backup, Offline());

    AssertEqual<string?>(null, engine.ActiveAdapterId,
        "Não deveria selecionar uma reserva indisponível.");
});

RunTest("Reserva com falhas repetidas deve ser desativada", () =>
{
    var engine = new FailoverDecisionEngine();
    var (primary, backup) = CreateAdapters();

    engine.Update(primary, Healthy(), backup, Healthy());

    engine.Update(primary, Offline(), backup, Healthy());
    engine.Update(primary, Offline(), backup, Healthy());

    AssertEqual(backup.Id, engine.ActiveAdapterId,
        "A reserva deveria estar ativa.");

    engine.Update(primary, Offline(), backup, Offline());

    AssertEqual(backup.Id, engine.ActiveAdapterId,
        "Uma falha isolada na reserva não deveria removê-la.");

    engine.Update(primary, Offline(), backup, Offline());

    AssertEqual<string?>(null, engine.ActiveAdapterId,
        "Duas falhas na reserva deveriam deixá-la inativa.");
});

FailoverStateStoreTests.Run(RunTest);
FailoverRecoveryAnalyzerTests.Run(RunTest);
FailoverStatePreparationTests.Run(RunTest);

Console.WriteLine();
Console.WriteLine("========================================");
Console.WriteLine($" RESULTADO: {passed} aprovados | {failed} reprovados");
Console.WriteLine("========================================");

return failed == 0 ? 0 : 1;


void RunTest(string name, Action test)
{
    try
    {
        test();

        passed++;

        Console.WriteLine($"[APROVADO] {name}");
    }
    catch (Exception ex)
    {
        failed++;

        Console.WriteLine($"[REPROVADO] {name}");
        Console.WriteLine($"  Motivo: {ex.Message}");
    }
}

static void AssertEqual<T>(
    T expected,
    T actual,
    string message)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException(
            $"{message} Esperado: {expected}; recebido: {actual}.");
    }
}

static (NetworkAdapterInfo Primary, NetworkAdapterInfo Backup)
    CreateAdapters()
{
    var primary = new NetworkAdapterInfo
    {
        Id = "PRIMARY-TEST",
        Name = "Ethernet Teste",
        Description = "Adaptador principal simulado",
        Category = "Ethernet",
        Status = "Conectado",
        IPv4Address = "192.168.1.10",
        Gateway = "192.168.1.1"
    };

    var backup = new NetworkAdapterInfo
    {
        Id = "BACKUP-TEST",
        Name = "USB Teste",
        Description = "Adaptador reserva simulado",
        Category = "Samsung USB",
        Status = "Conectado",
        IPv4Address = "10.88.167.10",
        Gateway = "10.88.167.1"
    };

    return (primary, backup);
}

static NetworkHealthResult Healthy()
{
    return new NetworkHealthResult
    {
        IsOnline = true,
        IsDegraded = false,
        Quality = "Boa",
        ResponseTimeMs = 20,
        SuccessfulTests = 6,
        FailedTests = 0,
        TotalTests = 6,
        FailureRatePercent = 0,
        Message = "Conexão simulada saudável."
    };
}

static NetworkHealthResult Offline()
{
    return new NetworkHealthResult
    {
        IsOnline = false,
        IsDegraded = false,
        Quality = "Offline",
        ResponseTimeMs = 0,
        SuccessfulTests = 0,
        FailedTests = 6,
        TotalTests = 6,
        FailureRatePercent = 100,
        Message = "Falha simulada."
    };
}

static NetworkHealthResult Degraded()
{
    return new NetworkHealthResult
    {
        IsOnline = true,
        IsDegraded = true,
        Quality = "Instável",
        ResponseTimeMs = 300,
        SuccessfulTests = 4,
        FailedTests = 2,
        TotalTests = 6,
        FailureRatePercent = 33.3,
        Message = "Degradação simulada."
    };
}

static int RunStoreWorker(string[] args)
{
    if (args.Length != 4)
    {
        Console.Error.WriteLine(
            "Uso: --store-worker <diretorio> <worker-id> <iteracoes>");

        return 2;
    }

    string directory = args[1];
    string workerId = args[2];

    if (!int.TryParse(args[3], out int iterations) ||
        iterations < 1 ||
        iterations > 1000)
    {
        Console.Error.WriteLine("Quantidade de iterações inválida.");
        return 2;
    }

    try
    {
        var store = new FailoverStateStore(directory);

        for (int i = 0; i < iterations; i++)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;

            var state = new FailoverState
            {
                Version = 1,
                OperationId = Guid.NewGuid(),
                CreatedAt = now,
                UpdatedAt = now,
                Status = FailoverOperationStatus.Preparing,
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

            store.Save(state);

            var loaded = store.Load();

            if (!loaded.IsValid || loaded.State is null)
            {
                throw new InvalidOperationException(
                    $"Worker {workerId}: estado inválido na iteração {i}.");
            }
        }

        Console.WriteLine(
            $"WORKER_OK: {workerId} concluiu {iterations} operações.");

        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(
            $"WORKER_ERROR: {workerId}: {ex}");

        return 1;
    }
}

static int RunAbandonMutexWorker(string[] args)
{
    if (args.Length != 3)
    {
        Console.Error.WriteLine(
            "Uso: --abandon-mutex-worker <diretorio> <arquivo-sinal>");

        return 2;
    }

    string directory = args[1];
    string signalPath = args[2];

    try
    {
        string filePath = Path.Combine(
            directory,
            "failover-state.json");

        string normalizedPath = Path.GetFullPath(filePath)
            .ToUpperInvariant();

        string pathHash = Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(normalizedPath)));

        string mutexName =
            $@"Global\NetRedirect.FailoverStateStore.{pathHash}";

        using var mutex = new Mutex(false, mutexName);

        bool acquired = mutex.WaitOne(
            TimeSpan.FromSeconds(15));

        if (!acquired)
        {
            throw new TimeoutException(
                "Worker não conseguiu adquirir o mutex.");
        }

        File.WriteAllText(
            signalPath,
            "MUTEX_ADQUIRIDO");

        Console.WriteLine("MUTEX_ADQUIRIDO");

        // Mantém o mutex adquirido até o processo ser encerrado.
        Thread.Sleep(Timeout.Infinite);

        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(
            $"ABANDON_WORKER_ERROR: {ex}");

        return 1;
    }
}