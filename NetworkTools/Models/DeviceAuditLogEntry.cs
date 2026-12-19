using System;

namespace NetworkTools.Models;

/// <summary>
/// Bản ghi nhật ký thay đổi phục vụ kiểm tra và truy vết quá khứ thiết bị.
/// </summary>
public sealed class DeviceAuditLogEntry
{
    public Guid EventId { get; set; } = Guid.NewGuid();
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public Guid DeviceId { get; set; }
    public string IpAddress { get; set; } = string.Empty;
    public string Actor { get; set; } = Environment.UserName;
    public string Source { get; set; } = "ManualEdit";
    public string Action { get; set; } = "Updated";
    public string FieldName { get; set; } = string.Empty;
    public string OldValue { get; set; } = string.Empty;
    public string NewValue { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;

    public string SummaryDisplay =>
        Action switch
        {
            "Created" => $"Thêm mới thiết bị ({NewValue})",
            "Deleted" => $"Xóa thiết bị ({OldValue})",
            _ => $"{FieldName}: \"{OldValue}\" → \"{NewValue}\""
        };
}
