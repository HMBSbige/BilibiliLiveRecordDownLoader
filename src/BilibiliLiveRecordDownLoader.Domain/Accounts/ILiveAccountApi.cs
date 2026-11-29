namespace BilibiliLiveRecordDownLoader.Domain.Accounts;

// 平台拒绝请求时抛 LivePlatformException，请求超时抛 TimeoutException，请求没有送达或应答无法解析时抛 LivePlatformUnavailableException
public interface ILiveAccountApi
{
	/// <returns>未登录时为空</returns>
	Task<LiveAccount?> GetCurrentUserAsync(CancellationToken cancellationToken);

	Task<QrCodeLoginTicket> CreateQrCodeLoginAsync(CancellationToken cancellationToken);

	Task<QrCodeLoginResult> PollQrCodeLoginAsync(string key, CancellationToken cancellationToken);

	Task<CookieRefreshInfo> GetCookieRefreshInfoAsync(string cookie, CancellationToken cancellationToken);

	/// <returns>旧 Cookie 在 <see cref="ConfirmCookieRefreshAsync"/> 之前仍然有效</returns>
	Task<LoginCredentials> RefreshCookieAsync(string cookie, string refreshToken, CookieRefreshInfo info, CancellationToken cancellationToken);

	/// <summary><paramref name="cookie"/> 是续期得到的新 Cookie，<paramref name="previousRefreshToken"/> 是续期之前的 refresh_token</summary>
	Task ConfirmCookieRefreshAsync(string cookie, string previousRefreshToken, CancellationToken cancellationToken);

	Task LogoutAsync(string cookie, CancellationToken cancellationToken);

	bool IsSameSession(string? x, string? y);

	string MergeCookie(string? cookie, string updates);

	/// <summary>从 Cookie 本身推测登录会话的过期时间</summary>
	DateTimeOffset? GetSessionExpiry(string? cookie);
}
