using System;
using System.Collections.Generic;

namespace NetworkTools.Models;

public sealed class DiagramNodePosition
{
    public Guid DeviceId { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
}

public sealed class DiagramLink
{
    public Guid LinkId { get; set; } = Guid.NewGuid();
    public Guid FromDeviceId { get; set; }
    public Guid ToDeviceId { get; set; }
    public string FromPort { get; set; } = string.Empty;
    public string ToPort { get; set; } = string.Empty;
    public string LinkType { get; set; } = "Ethernet";
    public string Notes { get; set; } = string.Empty;
}

public sealed class DiagramLayoutState
{
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
    public List<DiagramNodePosition> Nodes { get; set; } = new();
    public List<DiagramLink> Links { get; set; } = new();
}
