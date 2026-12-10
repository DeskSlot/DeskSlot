namespace DeskSlot.Web;

public record HoldRequest(int ServiceId, DateTime StartUtc, Guid? ReplaceReservationId);
public record BookRequest(Guid HoldId);
public record LoginRequest(string? Username, string? Password);
public record PasswordRequest(string? Old, string? New);
public record StartPageDto(string? Title, string? Subtitle, string? Body);
