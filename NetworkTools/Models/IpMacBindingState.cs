using System;
using System.Collections.Generic;

namespace NetworkTools.Models;

public enum BindingStatus
{
    Active,
    Stale,
    Conflict
}

public enum ChangeEventType
{
    NEW_BINDING,
    MAC_CHANGED,
    IP_CHANGED,
    IP_CONFLICT
}

public sealed class ScanObservation
{
    public string IpAddress { get; set; } = string.Empty;
    public string MacAddress { get; set; } = string.Empty;
    public string VlanOrSubnet { get; set; } = string.Empty;
    public DateTime ObservedAt { get; set; }
    public string EvidenceSource { get; set; } = string.Empty;
}

public sealed class CurrentBinding
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string VlanOrSubnet { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public string MacAddress { get; set; } = string.Empty;
    public DateTime ChangedSince { get; set; }
    public DateTime LastSeenAt { get; set; }
    public string EvidenceSource { get; set; } = string.Empty;
    public BindingStatus Status { get; set; }
}

public sealed class IpMacChangeLog
{
    public Guid LogId { get; set; } = Guid.NewGuid();
    public DateTime DetectedAt { get; set; }
    public string VlanOrSubnet { get; set; } = string.Empty;
    public ChangeEventType EventType { get; set; }
    public string IpAddress { get; set; } = string.Empty;
    public string? PreviousIpAddress { get; set; }
    public string MacAddress { get; set; } = string.Empty;
    public string? PreviousMacAddress { get; set; }
    public string EvidenceSource { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
}

public sealed class IpMacBindingState
{
    public List<CurrentBinding> CurrentBindings { get; set; } = new();
    public List<IpMacChangeLog> ChangeLogs { get; set; } = new();
}
