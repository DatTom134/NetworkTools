using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using NetworkTools.Models;

namespace NetworkTools.Services;

public sealed class DepartmentService
{
    public const string BuiltInDefaultDepartment = "Chưa có bộ phận";
    public static string DefaultLabel { get; set; } = BuiltInDefaultDepartment;

    private readonly string _filePath;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static bool IsSystemDefault(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;
        string trimmed = name.Trim();
        return string.Equals(trimmed, DefaultLabel, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, BuiltInDefaultDepartment, StringComparison.OrdinalIgnoreCase);
    }

    public static string ResolveEffective(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? DefaultLabel : raw.Trim();

    public static int RenameDefaultInInventory(IList<InventoryDevice> devices, string oldLabel, string newLabel)
    {
        string target = string.IsNullOrWhiteSpace(newLabel) ? BuiltInDefaultDepartment : newLabel.Trim();
        int count = 0;
        foreach (InventoryDevice d in devices)
        {
            if (string.IsNullOrWhiteSpace(d.Department) ||
                string.Equals(d.Department.Trim(), oldLabel, StringComparison.OrdinalIgnoreCase))
            {
                d.Department = target;
                count++;
            }
        }
        return count;
    }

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
