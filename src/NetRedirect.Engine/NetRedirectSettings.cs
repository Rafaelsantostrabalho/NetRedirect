
namespace NetRedirect.Engine;

public sealed class NetRedirectSettings
{
    // Nova configuração: identificadores das duas interfaces.
    public string? PrimaryAdapterId { get; set; }

    public string? BackupAdapterId { get; set; }

    // Compatibilidade com settings.json da versão anterior.
    // Será migrado para PrimaryAdapterId ao carregar.
    public string? SelectedAdapterId { get; set; }
}
