using System;
using System.IO;
using System.Text.Json;

namespace FtxDigitalConsole.Models;

/// <summary>
/// Local operator identity. Stored next to the running executable in
/// config.json and never committed to the repository.
/// </summary>
public sealed class OperatorConfig
{
    public string Callsign { get; set; } = string.Empty;
    public string Grid { get; set; } = string.Empty;

    public static string FilePath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");

    public static OperatorConfig Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                OperatorConfig? loaded = JsonSerializer.Deserialize<OperatorConfig>(File.ReadAllText(FilePath));
                if (loaded is not null)
                {
                    return loaded;
                }
            }
        }
        catch
        {
            // A corrupt or unreadable file must not prevent the app starting.
        }

        var created = new OperatorConfig();
        created.Save();
        return created;
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions
            {
                WriteIndented = true
            }));
        }
        catch
        {
            // Local config is best-effort; the app remains usable without it.
        }
    }
}
