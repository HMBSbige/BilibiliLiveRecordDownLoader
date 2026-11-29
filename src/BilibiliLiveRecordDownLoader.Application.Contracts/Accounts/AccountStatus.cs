namespace BilibiliLiveRecordDownLoader.Application.Contracts.Accounts;

/// <summary>不知道过期时间时 <paramref name="ExpiresAt"/> 为空；扫码登录的会话才能续期，<paramref name="IsRenewable"/> 才为 true</summary>
public sealed record AccountStatus(CurrentUserDto User, DateTimeOffset? ExpiresAt, bool IsRenewable);
