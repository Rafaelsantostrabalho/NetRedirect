
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NetRedirect.Engine;

public sealed class NetworkHealthResult
{
    public bool IsOnline { get; init; }
    public bool IsDegraded { get; init; }

    public string AdapterName { get; init; } = string.Empty;
    public string TestedAddress { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string Quality { get; init; } = "Desconhecida";

    public long ResponseTimeMs { get; init; }

    public int SuccessfulTests { get; init; }
    public int FailedTests { get; init; }
    public int TotalTests { get; init; }

    public double FailureRatePercent { get; init; }
}

public static class NetworkHealthChecker
{
    private static readonly IPAddress[] TestAddresses =
    [
        IPAddress.Parse("1.1.1.1"),
        IPAddress.Parse("9.9.9.9")
    ];

    private const int AttemptsPerAddress = 3;

    private static readonly TimeSpan TestTimeout =
        TimeSpan.FromSeconds(5);

    public static async Task<NetworkHealthResult> CheckAsync(
        NetworkAdapterInfo adapter)
    {
        var currentAdapter = NetworkAdapterInfo.GetAdapters()
            .FirstOrDefault(a => a.Id == adapter.Id);

        if (currentAdapter is null)
        {
            return Failure(
                adapter.Name,
                "Adaptador não encontrado.");
        }

        if (!currentAdapter.IsSelectable ||
            !IPAddress.TryParse(
                currentAdapter.IPv4Address,
                out var localAddress))
        {
            return Failure(
                currentAdapter.Name,
                "Adaptador sem IPv4 ou gateway disponível.");
        }

        var results = new List<(
            bool Success,
            string Address,
            long ResponseTimeMs,
            string Error)>();

        // Executa os testes sequencialmente.
        // Evita abrir seis conexões TCP simultâneas.
        foreach (var destination in TestAddresses)
        {
            for (int attempt = 0; attempt < AttemptsPerAddress; attempt++)
            {
                var result = await TryConnectAsync(
                    localAddress,
                    destination);

                results.Add(result);

                // Pequeno intervalo entre as tentativas.
                await Task.Delay(300);
            }
        }

        int total = results.Count;
        int successful = results.Count(r => r.Success);
        int failed = total - successful;

        double failureRate = total == 0
            ? 100
            : failed * 100d / total;

        var successfulResults = results
            .Where(r => r.Success)
            .ToList();

        long averageResponseTime = successfulResults.Count > 0
            ? (long)Math.Round(
                successfulResults.Average(r => r.ResponseTimeMs))
            : 0;

        string testedAddresses = string.Join(
            ", ",
            successfulResults
                .Select(r => r.Address)
                .Distinct());

        bool isOnline = successful > 0;

        string quality = CalculateQuality(
            isOnline,
            averageResponseTime,
            failureRate);

        string errorDetails = string.Join(
            " | ",
            results
                .Where(r => !r.Success)
                .Select(r => r.Error)
                .Where(e => !string.IsNullOrWhiteSpace(e))
                .Distinct()
                .Take(3));

        return new NetworkHealthResult
        {
            IsOnline = isOnline,
            IsDegraded = isOnline && quality != "Boa",

            AdapterName = currentAdapter.Name,
            TestedAddress = testedAddresses,

            ResponseTimeMs = averageResponseTime,

            SuccessfulTests = successful,
            FailedTests = failed,
            TotalTests = total,

            FailureRatePercent = Math.Round(
                failureRate, 1),

            Quality = quality,

            Message = BuildMessage(
                isOnline,
                quality,
                successful,
                failed,
                averageResponseTime,
                failureRate,
                errorDetails)
        };
    }

    private static async Task<(
        bool Success,
        string Address,
        long ResponseTimeMs,
        string Error)> TryConnectAsync(
            IPAddress localAddress,
            IPAddress destination)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var client = new TcpClient(
                AddressFamily.InterNetwork);

            using var cancellation =
                new CancellationTokenSource(TestTimeout);

            client.Client.Bind(
                new IPEndPoint(localAddress, 0));

            await client.ConnectAsync(
                destination,
                443,
                cancellation.Token);

            stopwatch.Stop();

            return (
                true,
                destination.ToString(),
                stopwatch.ElapsedMilliseconds,
                string.Empty);
        }
        catch (Exception ex) when (
            ex is SocketException or
            OperationCanceledException or
            NetworkInformationException or
            InvalidOperationException or
            ArgumentException)
        {
            stopwatch.Stop();

            return (
                false,
                destination.ToString(),
                stopwatch.ElapsedMilliseconds,
                $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string CalculateQuality(
        bool isOnline,
        long responseTime,
        double failureRate)
    {
        if (!isOnline)
            return "Offline";

        if (failureRate >= 50 || responseTime >= 600)
            return "Ruim";

        if (failureRate >= 25 || responseTime >= 250)
            return "Instável";

        return "Boa";
    }

    private static string BuildMessage(
        bool isOnline,
        string quality,
        int successful,
        int failed,
        long responseTime,
        double failureRate,
        string errorDetails)
    {
        if (!isOnline)
        {
            return string.IsNullOrWhiteSpace(errorDetails)
                ? "Nenhum servidor de teste respondeu."
                : $"Nenhum servidor respondeu. Erros: {errorDetails}";
        }

        string message =
            $"Qualidade: {quality}. " +
            $"Latência média: {responseTime} ms. " +
            $"Tentativas: {successful} sucesso(s), " +
            $"{failed} falha(s). " +
            $"Falhas: {failureRate:F1}%.";

        if (!string.IsNullOrWhiteSpace(errorDetails))
        {
            message += $" Erros: {errorDetails}";
        }

        return message;
    }

    private static NetworkHealthResult Failure(
        string adapterName,
        string message)
    {
        return new NetworkHealthResult
        {
            IsOnline = false,
            IsDegraded = false,
            AdapterName = adapterName,
            Quality = "Offline",
            TotalTests = TestAddresses.Length * AttemptsPerAddress,
            FailedTests = TestAddresses.Length * AttemptsPerAddress,
            FailureRatePercent = 100,
            Message = message
        };
    }
}

