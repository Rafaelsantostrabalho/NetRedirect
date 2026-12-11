using System.Text.Json;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using NetRedirect.Engine;
using System.Diagnostics;

internal static class FailoverStateStoreTests
{
      public static void Run(Action<string, Action> runTest)
    {
        runTest("Armazenamento salva e carrega estado válido", () =>
        {
            WithStore((store, _) =>
            {
                var original = CreateValidState();
                store.Save(original);
                var result = store.Load();

                Assert(result.Exists, "Arquivo deveria existir.");
                Assert(result.IsValid, result.Message);
                Assert(result.State is not null, "Estado não foi carregado.");

                AssertEqual(original.OperationId, result.State!.OperationId,
                    "Identificador da operação diferente.");

                AssertEqual(original.Primary!.AdapterId, result.State.Primary!.AdapterId,
                    "Adaptador principal diferente.");

                AssertEqual(original.Backup!.AdapterId, result.State.Backup!.AdapterId,
                    "Adaptador reserva diferente.");
            });
        });

        runTest("Armazenamento identifica ausência de arquivo", () =>
        {
            WithStore((store, _) =>
            {
                var result = store.Load();
                Assert(!result.Exists, "Arquivo não deveria existir.");
                Assert(!result.IsValid, "Estado ausente não deveria ser válido.");
                Assert(result.State is null, "Não deveria existir estado carregado.");
            });
        });

        runTest("JSON corrompido é rejeitado", () =>
        {
            WithStore((store, _) =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(store.StoragePath)!);
                File.WriteAllText(store.StoragePath, "{ JSON CORROMPIDO");
                var result = store.Load();
                Assert(result.Exists, "Arquivo deveria existir.");
                Assert(!result.IsValid, "JSON corrompido foi aceito.");
                Assert(result.State is null, "Estado corrompido foi carregado.");
            });
        });

        
        runTest("Arquivo principal com exatamente 64 KB é aceito", () =>
{
    WithStore((store, _) =>
    {
        var state = CreateValidState();

        // Gera o JSON usando o formato real do armazenamento.
        store.Save(state);
        string json = File.ReadAllText(store.StoragePath);

        int maxFileSize = 64 * 1024;
        int jsonSize = System.Text.Encoding.UTF8.GetByteCount(json);

        Assert(jsonSize < maxFileSize,
            "JSON de teste já atingiu o limite.");

        string paddedJson = json +
            new string(' ', maxFileSize - jsonSize);

        File.WriteAllText(store.StoragePath, paddedJson);

        AssertEqual(
            (long)maxFileSize,
            new FileInfo(store.StoragePath).Length,
            "Arquivo de teste não ficou exatamente com 64 KB.");

        var result = store.Load();

        Assert(result.Exists, "Arquivo deveria existir.");
        Assert(result.IsValid, result.Message);
        Assert(result.State is not null,
            "Estado válido não foi carregado.");

        AssertEqual(
            state.OperationId,
            result.State!.OperationId,
            "OperationId foi alterado.");
    });
}); 


                runTest("Arquivo principal acima de 64 KB é rejeitado", () =>
        {
            WithStore((store, _) =>
            {
                Directory.CreateDirectory(
                    Path.GetDirectoryName(store.StoragePath)!);

                File.WriteAllBytes(
                    store.StoragePath,
                    new byte[64 * 1024 + 1]);

                var result = store.Load();

                Assert(result.Exists,
                    "Arquivo deveria existir.");

                Assert(!result.IsValid,
                    "Arquivo acima de 64 KB foi aceito.");

                Assert(result.State is null,
                    "Estado de arquivo excessivamente grande foi carregado.");
            });
        });

        runTest("Interfaces duplicadas são rejeitadas", () =>
        {
            WithStore((store, _) =>
            {
                var state = CreateValidState();
                state.Backup!.InterfaceIndex = state.Primary!.InterfaceIndex;
                AssertThrows<InvalidDataException>(
                    () => store.Save(state),
                    "Deveria rejeitar índices duplicados.");
            });
        });

        runTest("Métricas inválidas são rejeitadas", () =>
        {
            WithStore((store, _) =>
            {
                var state = CreateValidState();
                state.Primary!.OriginalInterfaceMetric = 0;
                AssertThrows<InvalidDataException>(
                    () => store.Save(state),
                    "Deveria rejeitar métrica zero.");
            });
        });

        runTest("Interface ativa não registrada é rejeitada", () =>
        {
            WithStore((store, _) =>
            {
                var state = CreateValidState();
                state.IntendedActiveAdapterId = "UNKNOWN-ADAPTER";
                AssertThrows<InvalidDataException>(
                    () => store.Save(state),
                    "Deveria rejeitar adaptador desconhecido.");
            });
        });

        runTest("Estado adulterado no arquivo é rejeitado", () =>
{
    WithStore((store, _) =>
    {
        var state = CreateValidState();

        // Adultera o estado depois de sua criação.
        state.Backup!.InterfaceIndex =
            state.Primary!.InterfaceIndex;

        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters =
            {
                new System.Text.Json.Serialization.JsonStringEnumConverter(
                    namingPolicy: null,
                    allowIntegerValues: false)
            }
        };

        string json = JsonSerializer.Serialize(state, options);

        Directory.CreateDirectory(
            Path.GetDirectoryName(store.StoragePath)!);

        // Grava diretamente, sem passar pela validação do Save.
        File.WriteAllText(store.StoragePath, json);

        var result = store.Load();

        Assert(result.Exists, "Arquivo deveria existir.");
        Assert(!result.IsValid, "Estado adulterado foi aceito.");
        Assert(result.State is null,
            "Estado adulterado foi carregado.");
    });
});

                runTest("Armazenamento suporta operações concorrentes entre instâncias", () =>
        {
            WithStore((store1, directory) =>
            {
                var store2 = new FailoverStateStore(directory);

                var errors = new ConcurrentQueue<string>();
                using var startSignal = new ManualResetEventSlim(false);

                var workers = Enumerable.Range(0, 4)
                    .Select(workerId => Task.Run(() =>
                    {
                        var store = workerId % 2 == 0
                            ? store1
                            : store2;

                        startSignal.Wait();

                        for (int i = 0; i < 25; i++)
                        {
                            try
                            {
                                var state = CreateValidState();

                                state.OperationId = Guid.NewGuid();
                                state.UpdatedAt = DateTimeOffset.UtcNow;

                                store.Save(state);

                                var result = store.Load();

                                if (!result.Exists)
                                {
                                    throw new InvalidOperationException(
                                        "Arquivo desapareceu durante a concorrência.");
                                }

                                if (!result.IsValid || result.State is null)
                                {
                                    throw new InvalidOperationException(
                                        $"Estado inválido: {result.Message}");
                                }
                            }
                            catch (Exception ex)
                            {
                                errors.Enqueue(
                                    $"Trabalhador {workerId}: {ex.Message}");
                            }
                        }
                    }))
                    .ToArray();

                startSignal.Set();

                Task.WaitAll(workers);

                Assert(
                    errors.IsEmpty,
                    string.Join(Environment.NewLine, errors));

                var finalResult = store1.Load();

                Assert(finalResult.Exists,
                    "Arquivo final não existe.");

                Assert(finalResult.IsValid,
                    finalResult.Message);

                Assert(finalResult.State is not null,
                    "Estado final não foi carregado.");
            });
        });


        runTest("Falha após gravação temporária preserva estado anterior", () =>
        {
            WithStore((store, directory) =>
            {
                var original = CreateValidState();
                store.Save(original);

                var replacement = CreateValidState();
                replacement.OperationId = Guid.NewGuid();
                replacement.UpdatedAt = DateTimeOffset.UtcNow;

                var failingStore = new FailoverStateStore(
                    directory,
                    stage =>
                    {
                        if (stage == FailoverStateWriteStage.AfterTemporaryFileFlushed)
                            throw new IOException("Falha simulada após gravação.");
                    });

                AssertThrows<IOException>(
                    () => failingStore.Save(replacement),
                    "Deveria simular falha após gravação temporária.");

                var result = store.Load();

                Assert(result.IsValid, result.Message);
                AssertEqual(
                    original.OperationId,
                    result.State!.OperationId,
                    "O estado anterior deveria permanecer intacto.");

                Assert(
                    !File.Exists(store.StoragePath + ".bak"),
                    "Não deveria existir backup antes dessa etapa.");
            });
        });

                runTest("Save rejeita principal inválido sem alterar principal e backup", () =>
        {
            WithStore((store, _) =>
            {
                var original = CreateValidState();
                store.Save(original);

                string backupPath = store.StoragePath + ".bak";

                File.Copy(store.StoragePath, backupPath);

                byte[] invalidPrimary = [0x7B, 0x00, 0xFF, 0x7D];
                File.WriteAllBytes(store.StoragePath, invalidPrimary);

                byte[] originalBackup = File.ReadAllBytes(backupPath);

                var replacement = CreateValidState();
                replacement.OperationId = Guid.NewGuid();

                AssertThrows<JsonException>(
                    () => store.Save(replacement),
                    "Save deveria rejeitar o principal inválido.");

                Assert(
                    File.ReadAllBytes(store.StoragePath)
                        .SequenceEqual(invalidPrimary),
                    "O principal inválido deveria permanecer intacto.");

                Assert(
                    File.ReadAllBytes(backupPath)
                        .SequenceEqual(originalBackup),
                    "O backup deveria permanecer intacto.");
            });
        });


        runTest("Falha na publicação do backup preserva principal e remove temporários", () =>
{
    WithStore((store, directory) =>
    {
        var original = CreateValidState();
        store.Save(original);

        string backupPath = store.StoragePath + ".bak";

        // Ocupa o caminho do backup com um diretório.
        Directory.CreateDirectory(backupPath);

        var replacement = CreateValidState();
        replacement.OperationId = Guid.NewGuid();

        AssertThrows<UnauthorizedAccessException>(
            () => store.Save(replacement),
            "A publicação deveria falhar porque o destino é um diretório.");

        var primary = store.Load();

        Assert(primary.Exists && primary.IsValid,
            "O principal deveria continuar válido.");

        AssertEqual(
            original.OperationId,
            primary.State!.OperationId,
            "O principal deveria preservar o estado original.");

        Assert(
            Directory.Exists(backupPath),
            "O diretório que bloqueia o backup deveria permanecer.");

        Assert(
            !Directory.GetFiles(
                directory,
                Path.GetFileName(store.StoragePath) + ".*.tmp")
                .Any(),
            "Não deveriam restar arquivos temporários.");
    });
});

        runTest("Falha antes da substituição preserva principal e backup", () =>
        {
            WithStore((store, directory) =>
            {
                var original = CreateValidState();
                store.Save(original);

                var replacement = CreateValidState();
                replacement.OperationId = Guid.NewGuid();
                replacement.UpdatedAt = DateTimeOffset.UtcNow;

                var failingStore = new FailoverStateStore(
                    directory,
                    stage =>
                    {
                        if (stage == FailoverStateWriteStage.BeforeReplace)
                            throw new IOException("Falha simulada antes da substituição.");
                    });

                AssertThrows<IOException>(
                    () => failingStore.Save(replacement),
                    "Deveria simular falha antes da substituição.");

                var result = store.Load();

                Assert(result.IsValid, result.Message);

                AssertEqual(
                    original.OperationId,
                    result.State!.OperationId,
                    "O principal deveria preservar o estado anterior.");

                string backupPath = store.StoragePath + ".bak";

                Assert(File.Exists(backupPath),
                    "O backup deveria existir.");

                var backup = ReadStateFile(backupPath);

                AssertEqual(
                    original.OperationId,
                    backup.OperationId,
                    "O backup deveria conter o estado anterior.");
            });
        });


runTest("Falha após publicação do backup preserva principal e backup", () =>
{
    WithStore((store, directory) =>
    {
        var original = CreateValidState();
        store.Save(original);

        var replacement = CreateValidState();
        replacement.OperationId = Guid.NewGuid();

        var failingStore = new FailoverStateStore(
            directory,
            stage =>
            {
                if (stage == FailoverStateWriteStage.AfterBackupPublished)
                {
                    throw new IOException(
                        "Falha simulada após publicação do backup.");
                }
            });

        AssertThrows<IOException>(
            () => failingStore.Save(replacement),
            "A falha simulada deveria interromper a gravação.");

        var primary = store.Load();

        Assert(primary.Exists && primary.IsValid,
            "O principal deveria continuar válido.");

        AssertEqual(
            original.OperationId,
            primary.State!.OperationId,
            "O principal deveria preservar o estado original.");

        string backupPath = store.StoragePath + ".bak";

        Assert(File.Exists(backupPath),
            "O backup deveria existir.");

        var backup = ReadStateFile(backupPath);

        AssertEqual(
            original.OperationId,
            backup.OperationId,
            "O backup deveria preservar o estado original.");

        Assert(
            !Directory.GetFiles(
                directory,
                Path.GetFileName(store.StoragePath) + ".*.tmp")
                .Any(),
            "Não deveriam restar arquivos temporários.");
                 });
    });

        
runTest("Falha após cópia do backup remove temporário e preserva principal", () =>
{
    WithStore((store, directory) =>
    {
        var original = CreateValidState();
        store.Save(original);

        var replacement = CreateValidState();
        replacement.OperationId = Guid.NewGuid();

        var failingStore = new FailoverStateStore(
            directory,
            stage =>
            {
                if (stage == FailoverStateWriteStage.DuringBackupCopy)
                {
                    throw new IOException(
                        "Falha simulada durante a cópia do backup.");
                }
            });

        AssertThrows<IOException>(
            () => failingStore.Save(replacement),
            "A falha deveria interromper a gravação.");

        var primary = store.Load();

        Assert(primary.Exists && primary.IsValid,
            "O principal deveria continuar válido.");

        AssertEqual(
            original.OperationId,
            primary.State!.OperationId,
            "O principal deveria preservar o estado original.");

        Assert(
            !File.Exists(store.StoragePath + ".bak"),
            "Não deveria existir backup publicado.");

        Assert(
            !Directory.GetFiles(
                directory,
                Path.GetFileName(store.StoragePath) + ".*.tmp")
                .Any(),
            "Não deveriam restar arquivos temporários.");
    });
});



        runTest("Falha após substituição preserva novo principal e backup", () =>
        {
            WithStore((store, directory) =>
            {
                var original = CreateValidState();
                store.Save(original);

                var replacement = CreateValidState();
                replacement.OperationId = Guid.NewGuid();
                replacement.UpdatedAt = DateTimeOffset.UtcNow;

                var failingStore = new FailoverStateStore(
                    directory,
                    stage =>
                    {
                        if (stage == FailoverStateWriteStage.AfterReplace)
                            throw new IOException("Falha simulada após substituição.");
                    });

                AssertThrows<IOException>(
                    () => failingStore.Save(replacement),
                    "Deveria simular falha após substituição.");

                var result = store.Load();

                Assert(result.IsValid, result.Message);

                AssertEqual(
                    replacement.OperationId,
                    result.State!.OperationId,
                    "O principal deveria conter o estado novo.");

                string backupPath = store.StoragePath + ".bak";

                Assert(File.Exists(backupPath),
                    "O backup deveria continuar existindo.");

                var backup = ReadStateFile(backupPath);

                AssertEqual(
                    original.OperationId,
                    backup.OperationId,
                    "O backup deveria preservar o estado anterior.");
            });
        });


            runTest("Backup ausente é identificado", () =>
{
    WithStore((store, directory) =>
    {
        store.Save(CreateValidState());

        var result = store.LoadBackup();

        Assert(!result.Exists,
            "Não deveria existir backup após a primeira gravação.");

        Assert(!result.IsValid,
            "Backup ausente não deveria ser válido.");
    });
});

runTest("Backup anterior é carregado e validado", () =>
{
    WithStore((store, directory) =>
    {
        var original = CreateValidState();
        store.Save(original);

        var replacement = CreateValidState();
        replacement.OperationId = Guid.NewGuid();
        replacement.UpdatedAt = DateTimeOffset.UtcNow.AddSeconds(1);

        store.Save(replacement);

        var backup = store.LoadBackup();
        var primary = store.Load();

        Assert(backup.Exists, "O backup deveria existir.");
        Assert(backup.IsValid, "O backup deveria ser válido.");

        AssertEqual(
            original.OperationId,
            backup.State!.OperationId,
            "O backup deveria conter o estado original.");

        AssertEqual(
            replacement.OperationId,
            primary.State!.OperationId,
            "O estado principal deveria permanecer correto.");
    });
});

runTest("Backup corrompido é rejeitado sem alterar principal", () =>
{
    WithStore((store, directory) =>
    {
        var original = CreateValidState();
        store.Save(original);

        var replacement = CreateValidState();
        replacement.OperationId = Guid.NewGuid();
        replacement.UpdatedAt = DateTimeOffset.UtcNow.AddSeconds(1);

        store.Save(replacement);

        string backupPath = Path.Combine(
            directory,
            "failover-state.json.bak");

        File.WriteAllText(backupPath, "{ JSON CORROMPIDO");

        var backup = store.LoadBackup();
        var primary = store.Load();

        Assert(backup.Exists, "O backup deveria existir.");
        Assert(!backup.IsValid, "O backup corrompido deveria ser rejeitado.");

        AssertEqual(
            replacement.OperationId,
            primary.State!.OperationId,
            "O estado principal deveria permanecer correto.");
    });
});

    runTest("Backup acima de 64 KB é rejeitado sem alterar principal", () =>
    {
        WithStore((store, directory) =>
        {
            var original = CreateValidState();
            store.Save(original);

            string backupPath = store.StoragePath + ".bak";

            File.WriteAllBytes(
                backupPath,
                new byte[64 * 1024 + 1]);

            var backup = store.LoadBackup();
            var primary = store.Load();

            Assert(backup.Exists,
                "Backup deveria existir.");

            Assert(!backup.IsValid,
                "Backup acima de 64 KB foi aceito.");

            Assert(backup.State is null,
                "Estado do backup excessivamente grande foi carregado.");

            Assert(primary.Exists && primary.IsValid,
                "O principal deveria continuar válido.");

            AssertEqual(
                original.OperationId,
                primary.State!.OperationId,
                "O principal foi alterado.");
        });
    });
    
        runTest("Save rejeita estado acima de 64 KB sem alterar arquivos", () =>
    {
        WithStore((store, _) =>
        {
            var original = CreateValidState();
            store.Save(original);

            var replacement = CreateValidState();
            replacement.OperationId = Guid.NewGuid();
            replacement.UpdatedAt = DateTimeOffset.UtcNow.AddSeconds(1);

            store.Save(replacement);

            var oversized = CreateValidState();
            oversized.Primary!.InterfaceAlias =
                new string('A', 70_000);

            AssertThrows<InvalidOperationException>(
                () => store.Save(oversized),
                "Save deveria rejeitar estado acima de 64 KB.");

            var primary = store.Load();
            var backup = store.LoadBackup();

            Assert(primary.IsValid,
                "O principal deveria continuar válido.");

            Assert(backup.IsValid,
                "O backup deveria continuar válido.");

            AssertEqual(
                replacement.OperationId,
                primary.State!.OperationId,
                "O principal foi alterado.");

            AssertEqual(
                original.OperationId,
                backup.State!.OperationId,
                "O backup foi alterado.");
        });
    });

    runTest("Limpeza remove somente temporários com GUID válido", () =>
{
    WithStore((store, directory) =>
    {
        Directory.CreateDirectory(directory);

        string prefix = "failover-state.json.";

        string validTemporary = Path.Combine(
            directory,
            prefix + Guid.NewGuid().ToString("N") + ".tmp");

        string validBackupTemporary = Path.Combine(
            directory,
            prefix + Guid.NewGuid().ToString("N") + ".bak.tmp");

        string invalidPrefix = Path.Combine(
            directory,
            "failover-state.json-extra." + Guid.NewGuid().ToString("N") + ".tmp");

        string invalidSuffix = Path.Combine(
            directory,
            prefix + Guid.NewGuid().ToString("N") + ".bak");

        string unrelatedFile = Path.Combine(
            directory,
            "outro-arquivo." + Guid.NewGuid().ToString("N") + ".tmp");

        string invalidTemporary = Path.Combine(
            directory,
            prefix + "backup.tmp");

        string invalidBackupTemporary = Path.Combine(
            directory,
            prefix + "teste.bak.tmp");

        File.WriteAllText(validTemporary, "temporario");
        File.WriteAllText(validBackupTemporary, "backup temporario");
        File.WriteAllText(invalidTemporary, "arquivo preservado");
        File.WriteAllText(invalidBackupTemporary, "arquivo preservado");
        File.WriteAllText(invalidPrefix, "prefixo diferente");
        File.WriteAllText(invalidSuffix, "sufixo diferente");
        File.WriteAllText(unrelatedFile, "arquivo independente");

        store.Load();

        Assert(
            !File.Exists(validTemporary),
            "Temporário com GUID válido deveria ser removido.");

        Assert(
            !File.Exists(validBackupTemporary),
            "Temporário de backup com GUID válido deveria ser removido.");

        Assert(
            File.Exists(invalidTemporary),
            "Arquivo com identificador inválido deveria ser preservado.");

        Assert(
            File.Exists(invalidBackupTemporary),
            "Backup com identificador inválido deveria ser preservado.");

        Assert(
            File.Exists(invalidPrefix),
            "Arquivo com prefixo diferente deveria ser preservado.");

        Assert(
            File.Exists(invalidSuffix),
            "Arquivo com sufixo diferente deveria ser preservado.");

        Assert(
            File.Exists(unrelatedFile),
            "Arquivo independente deveria ser preservado."); 
    });
});
                runTest("Mutex abandonado é recuperado após encerramento do processo", () =>
        {
            WithStore((store, directory) =>
{
    Directory.CreateDirectory(directory);

    string signalPath = Path.Combine(
                    directory,
                    "mutex-acquired.signal");

                string processPath = Environment.ProcessPath
                    ?? throw new InvalidOperationException(
                        "Não foi possível identificar o processo atual.");

                string assemblyPath = Environment.GetCommandLineArgs()[0];

                var startInfo = new ProcessStartInfo(processPath)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                if (Path.GetFileNameWithoutExtension(processPath)
                    .Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                {
                    startInfo.ArgumentList.Add(assemblyPath);
                }

                startInfo.ArgumentList.Add("--abandon-mutex-worker");
                startInfo.ArgumentList.Add(directory);
                startInfo.ArgumentList.Add(signalPath);

                using var process = Process.Start(startInfo)
                    ?? throw new InvalidOperationException(
                        "Não foi possível iniciar o processo auxiliar.");

                try
                {
                    var timeout = Stopwatch.StartNew();

                    while (!File.Exists(signalPath) &&
                           !process.HasExited &&
                           timeout.Elapsed < TimeSpan.FromSeconds(15))
                    {
                        Thread.Sleep(25);
                    }

                    if (!File.Exists(signalPath))
{
    if (!process.HasExited)
    {
        process.Kill(entireProcessTree: true);
        process.WaitForExit(10000);
    }

    string output = process.StandardOutput.ReadToEnd();
    string error = process.StandardError.ReadToEnd();

    throw new InvalidOperationException(
        $"O processo auxiliar não confirmou a aquisição do mutex. " +
        $"ExitCode: {(process.HasExited ? process.ExitCode : -1)}. " +
        $"Saída: {output}. Erro: {error}");
}

                    Assert(
                        !process.HasExited,
                        "O processo auxiliar terminou antes de ser encerrado.");

                    process.Kill(entireProcessTree: true);

                    Assert(
                        process.WaitForExit(10000),
                        "O processo auxiliar não terminou no prazo.");

                    var replacement = CreateValidState();

                    store.Save(replacement);

                    var result = store.Load();

                    Assert(result.Exists, "Estado deveria existir.");
                    Assert(result.IsValid, result.Message);
                    AssertEqual(
                        replacement.OperationId,
                        result.State!.OperationId,
                        "O armazenamento não recuperou corretamente o mutex abandonado.");
                }
                finally
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                        process.WaitForExit(10000);
                    }
                }
            });
        });

    }

    private static void WithStore(Action<FailoverStateStore, string> test)
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            "NetRedirectTests",
            Guid.NewGuid().ToString("N"));

        try
        {
            var store = new FailoverStateStore(directory);
            test(store, directory);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static FailoverState CreateValidState()
    {
        var now = DateTimeOffset.UtcNow;
        return new FailoverState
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
    }


    private static FailoverState ReadStateFile(string path)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters =
            {
                new System.Text.Json.Serialization.JsonStringEnumConverter(
                    namingPolicy: null,
                    allowIntegerValues: false)
            }
        };

        string json = File.ReadAllText(path);

        var state = JsonSerializer.Deserialize<FailoverState>(
            json,
            options);

        if (state is null)
        {
            throw new InvalidDataException(
                "Não foi possível ler o estado do backup.");
        }

        return state;
    }


    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void AssertEqual<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(
                $"{message} Esperado: {expected}; recebido: {actual}.");
    }

    private static void AssertThrows<TException>(Action action, string message)
        where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(message);
    }

}
