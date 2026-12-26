using System;
using System.Collections.Generic;

namespace NetworkTools.Models;

public sealed class Topology3DPoint
{
    public double X { get; set; }
    public double Z { get; set; }
}

public sealed class Topology3DBuilding
{
    public string Name { get; set; } = "Tòa nhà chính";
    public int FloorCount { get; set; } = 3;
    public List<Topology3DPoint>? FloorPoints { get; set; }
}

public sealed class Topology3DLocationMapping
{
    public string Key { get; set; } = string.Empty;
    public string BuildingName { get; set; } = "Tòa nhà chính";
    public int FloorNumber { get; set; } = 1;
}

public sealed class Topology3DElement
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "room"; // room | wall | rack
    public string BuildingName { get; set; } = string.Empty;
    public int FloorNumber { get; set; } = 1;
    public string Label { get; set; } = string.Empty;
    public string Color { get; set; } = "#2563EB";
    public double X1 { get; set; }
    public double Z1 { get; set; }
    public double X2 { get; set; }
    public double Z2 { get; set; }
    public double? Width { get; set; }
    public double? Depth { get; set; }
    public double? Height { get; set; }
    public double? RotationDeg { get; set; }
    public List<Topology3DPoint>? Points { get; set; }
}

public sealed class Topology3DDevicePosition
{
    public Guid DeviceId { get; set; }
    public string BuildingName { get; set; } = string.Empty;
    public int FloorNumber { get; set; } = 1;
    public double X { get; set; }
    public double Z { get; set; }
}

public sealed class Topology3DCustomLink
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public Guid SourceId { get; set; }
    public Guid TargetId { get; set; }
    public string LinkType { get; set; } = "lan"; // lan | fiber | wifi
    public string Label { get; set; } = string.Empty;
}

public sealed class Topology3DSpaceConfig
{
    public List<Topology3DBuilding> Buildings { get; set; } = new()
    {
        new Topology3DBuilding { Name = "Khu Văn phòng", FloorCount = 3 },
        new Topology3DBuilding { Name = "Khu Xưởng / Kỹ thuật", FloorCount = 2 }
    };

    public List<Topology3DLocationMapping> Mappings { get; set; } = new();
    public List<Topology3DElement> Elements { get; set; } = new();
    public List<Topology3DDevicePosition> DevicePositions { get; set; } = new();
    public List<Guid> HiddenDeviceIds { get; set; } = new();
    public List<Topology3DCustomLink> CustomLinks { get; set; } = new();
}
