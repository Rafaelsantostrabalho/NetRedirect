
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NetRedirect.Engine;

public sealed class FailoverStateLoadResult
{
    public bool Exists { get; init; }
    public bool IsValid { get; init; }
    public FailoverState? State { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class FailoverStateStore
{
    private const int CurrentVersion = 1;
    private const long MaxFileSize = 64 * 1024;

    private static readonly TimeSpan MutexTimeout =
        TimeSpan.FromSeconds(15);

    private readonly object _syncLock = new();
    private readonly string _filePath;
    private readonly string _backupPath;
    private readonly string _mutexName;
    private readonly Action<FailoverStateWriteStage>? _writeStageCallback;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters =
        {
            new JsonStringEnumConverter(
                namingPolicy: null,
                allowIntegerValues: false)
        }
    };

    public FailoverStateStore(string? storageDirectory = null)
        : this(storageDirectory, null)
    {
    }

    internal FailoverStateStore(
        string? storageDirectory,
        Action<FailoverStateWriteStage>? writeStageCallback)
    {
        storageDirectory ??= Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "NetRedirect");

        _filePath = Path.GetFullPath(
            Path.Combine(
                storageDirectory,
                "failover-state.json"));

        _backupPath = _filePath + ".bak";
        _writeStageCallback = writeStageCallback;

        string normalizedPath = Path.GetFullPath(_filePath)
            .ToUpperInvariant();

        string pathHash = Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(normalizedPath)));

        _mutexName =
            $@"Global\NetRedirect.FailoverStateStore.{pathHash}";
    }

    public string StoragePath => _filePath;

    public void Save(FailoverState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        using var processLock = AcquireProcessLock();

        lock (_syncLock)
        {
            SaveCore(state);
        }
    }

    public bool TrySaveIfNoState(FailoverState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        using var processLock = AcquireProcessLock();

        lock (_syncLock)
        {
            ValidateState(state);

            if (File.Exists(_filePath) ||
                File.Exists(_backupPath))
            {
                return false;
            }

            SaveCore(state);
            return true;
        }
    }

    private void SaveCore(FailoverState state)
    {
        ValidateState(state);

        string? directory = Path.GetDirectoryName(_filePath);

        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException(
                "Diretório de armazenamento inválido.");
        }

        Directory.CreateDirectory(directory);
        CleanupAbandonedTemporaryFiles(directory);

        string operationId = Guid.NewGuid().ToString("N");

        string temporaryFile =
            _filePath + "." + operationId + ".tmp";

        string backupTemporaryFile =
            _filePath + "." + operationId + ".bak.tmp";

        try
        {
            string json = JsonSerializer.Serialize(
                state,
                JsonOptions);

            byte[] data = Encoding.UTF8.GetBytes(json);

            if (data.Length == 0 || data.Length > MaxFileSize)
            {
                throw new InvalidOperationException(
                    "O estado excede o tamanho permitido.");
            }

            using (var stream = new FileStream(
                temporaryFile,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None))
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }

            ValidateStateFile(temporaryFile);

            _writeStageCallback?.Invoke(
                FailoverStateWriteStage.AfterTemporaryFileFlushed);

            if (File.Exists(_filePath))
            {
                ValidateStateFile(_filePath);

                CopyFileAndFlush(
                    _filePath,
                    backupTemporaryFile,
                    () => _writeStageCallback?.Invoke(
                        FailoverStateWriteStage.DuringBackupCopy));

                ValidateStateFile(backupTemporaryFile);

                File.Move(
                    backupTemporaryFile,
                    _backupPath,
                    overwrite: true);

                _writeStageCallback?.Invoke(
                    FailoverStateWriteStage.AfterBackupPublished);
            }

            _writeStageCallback?.Invoke(
                FailoverStateWriteStage.BeforeReplace);

            if (File.Exists(_filePath))
            {
                File.Replace(
                    temporaryFile,
                    _filePath,
                    destinationBackupFileName: null,
                    ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(
                    temporaryFile,
                    _filePath);
            }

            _writeStageCallback?.Invoke(
                FailoverStateWriteStage.AfterReplace);
        }
        finally
        {
            TryDeleteTemporaryFile(temporaryFile);
            TryDeleteTemporaryFile(backupTemporaryFile);
        }
    }

    private static void CopyFileAndFlush(
        string sourcePath,
        string destinationPath,
        Action duringCopy)
    {
        using var source = new FileStream(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);

        using var destination = new FileStream(
            destinationPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None);

        source.CopyTo(destination);
        duringCopy();
        destination.Flush(flushToDisk: true);
    }

    private static void ValidateStateFile(string path)
    {
        string json = ReadBoundedTextFile(path);

        var state = JsonSerializer.Deserialize<FailoverState>(
            json,
            JsonOptions);

        if (state is null)
        {
            throw new InvalidDataException(
                "O arquivo não contém um estado válido.");
        }

        ValidateState(state);
    }

    private static string ReadBoundedTextFile(string path)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);

        if (stream.Length == 0)
        {
            throw new InvalidDataException(
                "Tamanho do arquivo de estado inválido.");
        }

        byte[] buffer = new byte[MaxFileSize + 1];
        int totalRead = 0;

        while (totalRead < buffer.Length)
        {
            int bytesRead = stream.Read(
                buffer,
                totalRead,
                buffer.Length - totalRead);

            if (bytesRead == 0)
            {
                break;
            }

            totalRead += bytesRead;
        }

        if (totalRead == 0 || totalRead > MaxFileSize)
        {
            throw new InvalidDataException(
                "Tamanho do arquivo de estado inválido.");
        }

        using var memoryStream = new MemoryStream(
            buffer,
            0,
            totalRead);

        using var reader = new StreamReader(
            memoryStream,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true);

        return reader.ReadToEnd();
    }

    private void CleanupAbandonedTemporaryFiles(string directory)
    {
        string filePrefix = Path.GetFileName(_filePath) + ".";
        string pattern = filePrefix + "*.tmp";

        try
        {
            foreach (string temporaryFile in
                Directory.EnumerateFiles(
                    directory,
                    pattern,
                    SearchOption.TopDirectoryOnly))
            {
                string fileName = Path.GetFileName(temporaryFile);

                if (!fileName.StartsWith(
                    filePrefix,
                    StringComparison.Ordinal))
                {
                    continue;
                }

                string remainder = fileName[filePrefix.Length..];

                string guidText;

                if (remainder.EndsWith(
                    ".bak.tmp",
                    StringComparison.Ordinal))
                {
                    guidText = remainder[..^".bak.tmp".Length];
                }
                else if (remainder.EndsWith(
                    ".tmp",
                    StringComparison.Ordinal))
                {
                    guidText = remainder[..^".tmp".Length];
                }
                else
                {
                    continue;
                }

                if (!Guid.TryParseExact(guidText, "N", out _))
                {
                    continue;
                }

                TryDeleteTemporaryFile(temporaryFile);
            }
        }
        catch (IOException)
        {
            // Temporários abandonados não substituem o estado principal.
        }
        catch (UnauthorizedAccessException)
        {
            // Não comprometer o estado principal por falha de limpeza.
        }
    }

    private static void TryDeleteTemporaryFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // O arquivo poderá ser tratado na próxima operação.
        }
        catch (UnauthorizedAccessException)
        {
            // Não comprometer o estado principal por falha de limpeza.
        }
    }

    public FailoverStateLoadResult Load()
    {
        using var processLock = AcquireProcessLock();

        lock (_syncLock)
        {
            string? directory = Path.GetDirectoryName(_filePath);

            if (!string.IsNullOrWhiteSpace(directory) &&
                Directory.Exists(directory))
            {
                CleanupAbandonedTemporaryFiles(directory);
            }

            if (!File.Exists(_filePath))
            {
                return new FailoverStateLoadResult
                {
                    Exists = false,
                    IsValid = false,
                    Message = "Nenhum estado de failover foi encontrado."
                };
            }

            try
            {
                string json = ReadBoundedTextFile(_filePath);

                var state = JsonSerializer.Deserialize<FailoverState>(
                    json,
                    JsonOptions);

                if (state is null)
                {
                    throw new InvalidDataException(
                        "O arquivo não contém um estado válido.");
                }

                ValidateState(state);

                return new FailoverStateLoadResult
                {
                    Exists = true,
                    IsValid = true,
                    State = state,
                    Message = "Estado de failover carregado e validado."
                };
            }
            catch (Exception ex) when (
                ex is IOException or
                UnauthorizedAccessException or
                JsonException or
                InvalidDataException or
                InvalidOperationException or
                ArgumentException)
            {
                return new FailoverStateLoadResult
                {
                    Exists = true,
                    IsValid = false,
                    State = null,
                    Message =
                        $"Estado inválido. Operação bloqueada: {ex.Message}"
                };
            }
        }
    }

    public FailoverStateLoadResult LoadBackup()
    {
        using var processLock = AcquireProcessLock();

        lock (_syncLock)
        {
            if (!File.Exists(_backupPath))
            {
                return new FailoverStateLoadResult
                {
                    Exists = false,
                    IsValid = false,
                    Message = "Nenhum backup de estado foi encontrado."
                };
            }

            try
            {
                string json = ReadBoundedTextFile(_backupPath);

                var state = JsonSerializer.Deserialize<FailoverState>(
                    json,
                    JsonOptions);

                if (state is null)
                {
                    throw new InvalidDataException(
                        "O backup não contém um estado válido.");
                }

                ValidateState(state);

                return new FailoverStateLoadResult
                {
                    Exists = true,
                    IsValid = true,
                    State = state,
                    Message = "Backup carregado e validado."
                };
            }
            catch (Exception ex) when (
                ex is IOException or
                UnauthorizedAccessException or
                JsonException or
                InvalidDataException or
                InvalidOperationException or
                ArgumentException)
            {
                return new FailoverStateLoadResult
                {
                    Exists = true,
                    IsValid = false,
                    State = null,
                    Message =
                        $"Backup inválido. Recuperação bloqueada: {ex.Message}"
                };
            }
        }
    }

    private IDisposable AcquireProcessLock()
    {
        var mutex = new Mutex(false, _mutexName);
        bool acquired = false;

        try
        {
            try
            {
                acquired = mutex.WaitOne(MutexTimeout);
            }
            catch (AbandonedMutexException)
            {
                // O processo anterior terminou sem liberar o Mutex.
                // O Windows concede sua posse a este processo.
                acquired = true;
            }

            if (!acquired)
            {
                throw new TimeoutException(
                    "Não foi possível obter o bloqueio do armazenamento.");
            }

            return new MutexReleaser(mutex);
        }
        catch
        {
            if (acquired)
            {
                mutex.ReleaseMutex();
            }

            mutex.Dispose();
            throw;
        }
    }

    private sealed class MutexReleaser : IDisposable
    {
        private readonly Mutex _mutex;
        private bool _disposed;

        public MutexReleaser(Mutex mutex)
        {
            _mutex = mutex;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            try
            {
                _mutex.ReleaseMutex();
            }
            finally
            {
                _mutex.Dispose();
            }
        }
    }

    private static void ValidateState(FailoverState state)
    {
        if (state.Version != CurrentVersion)
        {
            throw new InvalidDataException(
                "Versão do estado não suportada.");
        }

        if (state.OperationId == Guid.Empty)
        {
            throw new InvalidDataException(
                "Identificador da operação inválido.");
        }

        if (!Enum.IsDefined(state.Status) ||
            state.Status == FailoverOperationStatus.None)
        {
            throw new InvalidDataException(
                "Estado da operação inválido.");
        }

        if (state.CreatedAt == default ||
            state.UpdatedAt == default ||
            state.UpdatedAt < state.CreatedAt)
        {
            throw new InvalidDataException(
                "Datas da operação inválidas.");
        }

        if (state.Primary is null || state.Backup is null)
        {
            throw new InvalidDataException(
                "As interfaces principal e reserva são obrigatórias.");
        }

        ValidateInterface(state.Primary);
        ValidateInterface(state.Backup);

        if (state.Primary.AdapterId == state.Backup.AdapterId ||
            state.Primary.InterfaceIndex == state.Backup.InterfaceIndex ||
            string.Equals(
                state.Primary.InterfaceAlias,
                state.Backup.InterfaceAlias,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                "As interfaces principal e reserva devem ser diferentes.");
        }

        if (string.IsNullOrWhiteSpace(state.IntendedActiveAdapterId) ||
            (state.IntendedActiveAdapterId != state.Primary.AdapterId &&
             state.IntendedActiveAdapterId != state.Backup.AdapterId))
        {
            throw new InvalidDataException(
                "A interface ativa pretendida não corresponde às interfaces registradas.");
        }
    }

    private static void ValidateInterface(
        FailoverInterfaceState adapter)
    {
        if (string.IsNullOrWhiteSpace(adapter.AdapterId))
        {
            throw new InvalidDataException(
                "Identificador do adaptador ausente.");
        }

        if (string.IsNullOrWhiteSpace(adapter.InterfaceAlias))
        {
            throw new InvalidDataException(
                "Nome da interface ausente.");
        }

        if (adapter.InterfaceIndex <= 0)
        {
            throw new InvalidDataException(
                "Índice da interface inválido.");
        }

        if (!IPAddress.TryParse(adapter.Gateway, out var gateway) ||
            gateway.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
            gateway.Equals(IPAddress.Any))
        {
            throw new InvalidDataException(
                "Gateway IPv4 inválido.");
        }

        if (adapter.OriginalAutomaticMetric is not "Enabled" and not "Disabled")
        {
            throw new InvalidDataException(
                "Configuração original de métrica automática inválida.");
        }

        if (adapter.AppliedAutomaticMetric is not "Enabled" and not "Disabled")
        {
            throw new InvalidDataException(
                "Configuração aplicada de métrica automática inválida.");
        }

        if (adapter.OriginalInterfaceMetric is < 1 or > 9999 ||
            adapter.AppliedInterfaceMetric is < 1 or > 9999)
        {
            throw new InvalidDataException(
                "Valor de métrica fora do intervalo permitido.");
        }
    }
}
