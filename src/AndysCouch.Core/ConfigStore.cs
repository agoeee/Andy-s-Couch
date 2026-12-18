using System.Text.Json;

namespace AndysCouch.Core;

public sealed class ConfigStore
{
    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string Path { get; }

    public ConfigStore(string path) => Path = path;

    public static string DefaultDataFolder =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AndysCouch");

    /// <summary>Loads the config, creating it with defaults on first run. A broken file is kept as .bak and replaced.</summary>
    public AppConfig Load()
    {
        AppConfig? cfg = null;
        if (File.Exists(Path))
        {
            try
            {
                cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(Path), Options);
            }
            catch (JsonException)
            {
                File.Copy(Path, Path + ".bak", overwrite: true);
            }
        }

        cfg ??= AppConfig.CreateDefault();
        cfg.FillMissingFromDefaults();
        Save(cfg);
        return cfg;
    }

    public void Save(AppConfig cfg)
    {
        var dir = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = Path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(cfg, Options));
        File.Move(tmp, Path, overwrite: true);
    }
}
