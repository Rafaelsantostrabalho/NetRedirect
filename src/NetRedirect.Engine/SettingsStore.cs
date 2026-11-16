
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

            return JsonSerializer.Deserialize<NetRedirectSettings>(json)
                   ?? new NetRedirectSettings();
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

