using System;
using System.IO;
using System.Text.Json;
using NetworkTools.Models;

namespace NetworkTools.Services;

public sealed class Topology3DSpaceService
{
    private readonly string _filePath;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public Topology3DSpaceService(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetworkTools",
            "topology-3d-space.json");
    }

    public Topology3DSpaceConfig Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new Topology3DSpaceConfig();
            }

            string json = File.ReadAllText(_filePath);
            Topology3DSpaceConfig? loaded = JsonSerializer.Deserialize<Topology3DSpaceConfig>(json);
            if (loaded is null || loaded.Buildings.Count == 0)
            {
                return new Topology3DSpaceConfig();
            }

            return loaded;
        }
        catch
        {
            return new Topology3DSpaceConfig();
        }
    }

    public void Save(Topology3DSpaceConfig config)
    {
        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(_filePath, json);
    }
}
