using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NetworkTools.Services;

public sealed class DepartmentService
{
    private readonly string _filePath;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public DepartmentService(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetworkTools",
            "departments.json");
    }

    public List<string> Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new List<string>();
            }

            string json = File.ReadAllText(_filePath);
            List<string>? loaded = JsonSerializer.Deserialize<List<string>>(json);
            return Normalize(loaded);
        }
        catch
        {
            return new List<string>();
        }
    }

    public void Save(IEnumerable<string> departments)
    {
        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        List<string> normalized = Normalize(departments);
        string json = JsonSerializer.Serialize(normalized, JsonOptions);
        File.WriteAllText(_filePath, json);
    }

    private static List<string> Normalize(IEnumerable<string>? items)
    {
        if (items is null)
        {
            return new List<string>();
        }

        return items
            .Select(s => s?.Trim() ?? string.Empty)
            .Where(s => !string.IsNullOrEmpty(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}
