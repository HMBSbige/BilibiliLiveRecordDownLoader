namespace BilibiliLiveRecordDownLoader.Domain.Accounts;

/// <summary><paramref name="Timestamp"/> 是服务器时间的毫秒数，续期时要用它而不是本地时间</summary>
public sealed record CookieRefreshInfo(bool IsRefreshNeeded, long Timestamp);
