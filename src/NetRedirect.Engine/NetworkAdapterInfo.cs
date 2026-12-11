
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NetRedirect.Engine;

public sealed class NetworkAdapterInfo
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Category { get; init; } = "Outro";
    public string Status { get; init; } = string.Empty;
    public string IPv4Address { get; init; } = "Não disponível";
    public string Gateway { get; init; } = "Não disponível";
    public double SpeedMbps { get; init; }

    public bool IsConnected => Status == "Conectado";

    public bool IsSelectable =>
        IsConnected &&
        IPAddress.TryParse(IPv4Address, out var ip) &&
        ip.AddressFamily == AddressFamily.InterNetwork &&
        IPAddress.TryParse(Gateway, out var gateway) &&
        gateway.AddressFamily == AddressFamily.InterNetwork &&
        !IPAddress.Any.Equals(gateway);

    public static IReadOnlyList<NetworkAdapterInfo> GetAdapters()
    {
        var adapters = new List<NetworkAdapterInfo>();

        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (!IsRelevantAdapter(adapter))
                continue;

            string ipv4Address = "Não disponível";
            string gatewayAddress = "Não disponível";

            try
            {
                var properties = adapter.GetIPProperties();

                var ipv4 = properties.UnicastAddresses
                    .FirstOrDefault(address =>
                        address.Address.AddressFamily ==
                        AddressFamily.InterNetwork);

                var gateway = properties.GatewayAddresses
                    .Select(g => g.Address)
                    .FirstOrDefault(address =>
                        address.AddressFamily ==
                        AddressFamily.InterNetwork &&
                        !IPAddress.Any.Equals(address));

                ipv4Address = ipv4?.Address.ToString()
                    ?? "Não disponível";

                gatewayAddress = gateway?.ToString()
                    ?? "Não disponível";
            }
            catch (NetworkInformationException)
            {
                // Preserva o adaptador mesmo quando não for possível
                // consultar suas propriedades de rede.
            }
            catch (InvalidOperationException)
            {
                // A interface pode mudar de estado durante a consulta.
            }

            // O adaptador é adicionado mesmo sem IPv4 ou gateway.
            adapters.Add(new NetworkAdapterInfo
            {
                Id = adapter.Id,
                Name = adapter.Name,
                Description = adapter.Description,
                Category = IdentifyCategory(
                    adapter.Name,
                    adapter.Description),

                Status = adapter.OperationalStatus ==
                         OperationalStatus.Up
                    ? "Conectado"
                    : "Desconectado",

                IPv4Address = ipv4Address,
                Gateway = gatewayAddress,

                SpeedMbps = adapter.Speed > 0
                    ? Math.Round(
                        adapter.Speed / 1_000_000d, 1)
                    : 0
            });
        }

        return adapters
            .OrderByDescending(adapter => adapter.IsConnected)
            .ThenBy(adapter => adapter.Name)
            .ToList();
    }

    private static bool IsRelevantAdapter(NetworkInterface adapter)
    {
        if (adapter.NetworkInterfaceType is
            NetworkInterfaceType.Loopback or
            NetworkInterfaceType.Tunnel)
        {
            return false;
        }

        string identifier =
            $"{adapter.Name} {adapter.Description}";

        string[] ignored =
        [
            "WAN Miniport",
            "ExitLag NDIS",
            "QoS Packet Scheduler",
            "WFP ",
            "Hyper-V",
            "vSwitch",
            "Kernel Debug",
            "RAS Async Adapter"
        ];

        return !ignored.Any(term =>
            identifier.Contains(
                term,
                StringComparison.OrdinalIgnoreCase));
    }

    private static string IdentifyCategory(
        string name,
        string description)
    {
        var identifier = $"{name} {description}";

        if (identifier.Contains(
            "Samsung",
            StringComparison.OrdinalIgnoreCase))
        {
            return "Samsung USB";
        }

        if (identifier.Contains(
                "RNDIS",
                StringComparison.OrdinalIgnoreCase) ||
            identifier.Contains(
                "Remote NDIS",
                StringComparison.OrdinalIgnoreCase))
        {
            return "USB/RNDIS";
        }

        if (identifier.Contains(
            "Realtek",
            StringComparison.OrdinalIgnoreCase))
        {
            return "Ethernet";
        }

        return "Outro";
    }
}
