namespace BilibiliLiveRecordDownLoader.Application.Contracts.Accounts;

public interface IAccountAppService
{
	Task<string?> GetCookieAsync(CancellationToken cancellationToken = default);

	// SESSDATA 变了就是另一个会话，扫码登录的 refresh_token 和有效期随之丢弃
	Task SetCookieAsync(string? cookie, CancellationToken cancellationToken = default);

	// 未登录时为空
	Task<AccountStatus?> GetStatusAsync(CancellationToken cancellationToken = default);

	// 只续期扫码登录的会话；失败只记日志，不抛出
	Task<CookieRenewal> RenewCookieAsync(CancellationToken cancellationToken = default);

	// 请求超时时抛 UserFriendlyException
	Task<QrCodeLoginTicketDto> CreateQrCodeLoginAsync(CancellationToken cancellationToken = default);

	// 每秒查一次并给出状态，登录成功或二维码过期后结束；平台不可达或请求超时连续 5 次才抛出最后一次的异常，其他失败立即抛出
	// 最后一次是请求超时时抛 UserFriendlyException
	IAsyncEnumerable<QrCodeLoginState> WatchQrCodeLoginAsync(string key, CancellationToken cancellationToken = default);

	// 只有扫码登录的会话才在服务器上注销：手动填的 Cookie 可能和浏览器共用
	Task LogoutAsync(CancellationToken cancellationToken = default);
}
