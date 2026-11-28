using System.Diagnostics.CodeAnalysis;

namespace BilibiliLiveRecordDownLoader.Domain.Accounts;

/// <summary>
/// 当前的登录会话。refresh_token 只能续期签发它的那个会话，过期时间也只属于那个会话，
/// 所以换会话时三项要一起换；三项都原样保留手改配置里的值，包括没有 Cookie 却有 refresh_token 的情况
/// </summary>
/// <param name="RefreshToken">只有扫码登录才有，续期 Cookie 要用</param>
/// <param name="ExpiresAt">扫码登录或续期时 SESSDATA 的过期时间</param>
public sealed record LoginSession(string? Cookie, string? RefreshToken, DateTimeOffset? ExpiresAt)
{
	public static LoginSession Empty { get; } = new(null, null, null);

	public bool IsRenewable => RefreshToken is not null;

	public static LoginSession From(LoginCredentials credentials)
	{
		return new LoginSession(credentials.Cookie, credentials.RefreshToken, credentials.ExpiresAt);
	}

	// 同一会话只是改了别的条目时，refresh_token 仍然能续期它；换了会话就不能再用旧的
	public LoginSession WithManualCookie(string? cookie, Func<string?, string?, bool> isSameSession)
	{
		return isSameSession(Cookie, cookie) ? this with { Cookie = cookie } : new LoginSession(cookie, null, null);
	}

	// 期间重新登录得到的新 refresh_token 不能清，失效的也不是当前会话
	public bool TryDiscardRefreshToken(string expected, [NotNullWhen(true)] out LoginSession? discarded)
	{
		if (RefreshToken != expected)
		{
			discarded = null;
			return false;
		}

		discarded = this with { RefreshToken = null };
		return true;
	}

	// 续期期间重新登录或换了 SESSDATA 时 refresh_token 已经变了，不能覆盖
	public bool TryApplyRenewal(string expectedRefreshToken, LoginCredentials renewed, Func<string?, string, string> mergeCookie, [NotNullWhen(true)] out LoginSession? applied)
	{
		if (RefreshToken != expectedRefreshToken)
		{
			applied = null;
			return false;
		}

		applied = new LoginSession(mergeCookie(Cookie, renewed.Cookie), renewed.RefreshToken, renewed.ExpiresAt);
		return true;
	}

	// 手动填的 Cookie 没有记下过期时间，只能从 SESSDATA 推测
	public DateTimeOffset? GetExpiry(Func<string?, DateTimeOffset?> getSessionExpiry)
	{
		return ExpiresAt ?? getSessionExpiry(Cookie);
	}
}
