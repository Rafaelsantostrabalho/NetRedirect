
using NetRedirect.Engine;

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

    engine.Update(
        primary, Healthy(),
        backup, Healthy());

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
