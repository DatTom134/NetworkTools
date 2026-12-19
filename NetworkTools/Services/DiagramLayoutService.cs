using System;
using System.IO;
using System.Text;
using System.Text.Json;
using NetworkTools.Models;

namespace NetworkTools.Services;

/// <summary>
/// Lưu và nạp vị trí kéo-thả của thiết bị cùng các đường kết nối thủ công trên sơ đồ hạ tầng.
/// </summary>
public sealed class DiagramLayoutService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly object _syncRoot = new();

    public DiagramLayoutService(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NetworkTools",
                "diagram-layout.json")
            : filePath;
    }

    public DiagramLayoutState Load()
    {
        lock (_syncRoot)
        {
            if (!File.Exists(_filePath))
            {
                return new DiagramLayoutState();
            }

            try
            {
                string json = File.ReadAllText(_filePath, Encoding.UTF8);
                DiagramLayoutState? state = JsonSerializer.Deserialize<DiagramLayoutState>(json, JsonOptions);
                if (state is null)
                {
                    return new DiagramLayoutState();
                }

                state.Nodes ??= new();
                state.Links ??= new();
                return state;
            }
            catch
            {
                return new DiagramLayoutState();
            }
        }
    }

    public void Save(DiagramLayoutState state)
    {
        lock (_syncRoot)
        {
            string? dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            state.UpdatedAt = DateTime.Now;
            string json = JsonSerializer.Serialize(state, JsonOptions);
            File.WriteAllText(_filePath, json, new UTF8Encoding(false));
        }
    }
}
