
using System.Text.Json;

namespace NetRedirect.Engine;

public static class SettingsStore
{
    private static readonly string DirectoryPath =
        Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "NetRedirect");

    private static readonly string FilePath =
        Path.Combine(DirectoryPath, "settings.json");

    public static NetRedirectSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return new NetRedirectSettings();

            string json = File.ReadAllText(FilePath);

            NetRedirectSettings settings =
                JsonSerializer.Deserialize<NetRedirectSettings>(json)
                ?? new NetRedirectSettings();

            // Migração da configuração antiga.
            if (string.IsNullOrWhiteSpace(settings.PrimaryAdapterId) &&
                !string.IsNullOrWhiteSpace(settings.SelectedAdapterId))
            {
                settings.PrimaryAdapterId = settings.SelectedAdapterId;
                settings.SelectedAdapterId = null;

                try
                {
                    Save(settings);
                }
                catch (Exception ex) when (
                    ex is IOException or
                    UnauthorizedAccessException)
                {
                    // Mantém a configuração migrada em memória.
                }
            }

            return settings;
        }
        catch (Exception ex) when (
            ex is IOException or
            UnauthorizedAccessException or
            JsonException)
        {
            return new NetRedirectSettings();
        }
    }

    public static void Save(NetRedirectSettings settings)
    {
        Directory.CreateDirectory(DirectoryPath);

        string json = JsonSerializer.Serialize(
            settings,
            new JsonSerializerOptions
            {
                WriteIndented = true
            });

        string temporaryFile = FilePath + ".tmp";

        File.WriteAllText(temporaryFile, json);

        File.Move(temporaryFile, FilePath, true);
    }
}
