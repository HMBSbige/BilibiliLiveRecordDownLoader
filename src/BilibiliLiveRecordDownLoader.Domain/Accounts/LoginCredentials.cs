namespace BilibiliLiveRecordDownLoader.Domain.Accounts;

/// <summary><paramref name="Cookie"/> 只含响应设置的条目</summary>
public sealed record LoginCredentials(string Cookie, string? RefreshToken, DateTimeOffset? ExpiresAt);
