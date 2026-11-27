using BilibiliLive;
using BilibiliLive.Http;
using System.Runtime.CompilerServices;
using BiliModels = BilibiliLive.Models;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Bilibili;

internal sealed class BilibiliLivePlatform(BilibiliApiClient apiClient) : ILiveRoomApi, IStreamCandidateApi, ILiveAccountApi
{
	public async Task<LiveRoomInfo> GetRoomInfoAsync(long roomId, CancellationToken cancellationToken)
	{
		return (await CallAsync(apiClient.GetRoomInfoAsync(roomId, cancellationToken))).ToDomain();
	}

	public async Task<IReadOnlyList<LiveRoomInfo>> GetRoomInfosAsync(IReadOnlyCollection<long> roomIds, CancellationToken cancellationToken)
	{
		return [.. (await CallAsync(apiClient.GetRoomInfosAsync(roomIds, cancellationToken))).Select(static info => info.ToDomain())];
	}

	public async IAsyncEnumerable<FollowedRoom> GetFollowedRoomsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
	{
		await using IAsyncEnumerator<BiliModels.FollowedLiveRoom> rooms = apiClient.GetFollowedRoomsAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);

		while (await CallAsync(rooms.MoveNextAsync()))
		{
			yield return rooms.Current.ToDomain();
		}
	}

	public async Task<StreamListing> GetStreamCandidatesAsync(long roomId, long qn, CancellationToken cancellationToken)
	{
		return (await CallAsync(apiClient.GetStreamCandidatesAsync(roomId, qn, cancellationToken))).ToDomain();
	}

	public async Task<IReadOnlyList<StreamCandidate.Variant>> GetMasterPlaylistVariantsAsync(long roomId, long qn, CancellationToken cancellationToken)
	{
		return [.. (await CallAsync(apiClient.GetMasterPlaylistVariantsAsync(roomId, qn, cancellationToken))).Select(static variant => variant.ToDomain())];
	}

	public async Task<LiveAccount?> GetCurrentUserAsync(CancellationToken cancellationToken)
	{
		return (await CallAccountAsync(apiClient.GetCurrentUserAsync(cancellationToken)))?.ToDomain();
	}

	public async Task<QrCodeLoginTicket> CreateQrCodeLoginAsync(CancellationToken cancellationToken)
	{
		return (await CallAccountAsync(apiClient.CreateQrCodeLoginAsync(cancellationToken))).ToDomain();
	}

	public async Task<QrCodeLoginResult> PollQrCodeLoginAsync(string key, CancellationToken cancellationToken)
	{
		return (await CallAccountAsync(apiClient.PollQrCodeLoginAsync(key, cancellationToken))).ToDomain();
	}

	public async Task<CookieRefreshInfo> GetCookieRefreshInfoAsync(string cookie, CancellationToken cancellationToken)
	{
		return (await CallAccountAsync(apiClient.GetCookieRefreshInfoAsync(cookie, cancellationToken))).ToDomain();
	}

	public async Task<LoginCredentials> RefreshCookieAsync(string cookie, string refreshToken, CookieRefreshInfo info, CancellationToken cancellationToken)
	{
		return (await CallAccountAsync(apiClient.RefreshCookieAsync(cookie, refreshToken, info.ToBilibili(), cancellationToken))).ToDomain();
	}

	public async Task ConfirmCookieRefreshAsync(string cookie, string previousRefreshToken, CancellationToken cancellationToken)
	{
		await CallAccountAsync(apiClient.ConfirmCookieRefreshAsync(cookie, previousRefreshToken, cancellationToken));
	}

	public async Task LogoutAsync(string cookie, CancellationToken cancellationToken)
	{
		await CallAccountAsync(apiClient.LogoutAsync(cookie, cancellationToken));
	}

	public bool IsSameSession(string? x, string? y)
	{
		return BilibiliCookie.IsSameSession(x, y);
	}

	public string MergeCookie(string? cookie, string updates)
	{
		return BilibiliCookie.Merge(cookie, updates);
	}

	public DateTimeOffset? GetSessionExpiry(string? cookie)
	{
		return BilibiliCookie.GetSessionExpiry(cookie);
	}

	private static async Task<T> CallAsync<T>(Task<T> request)
	{
		try
		{
			return await request;
		}
		catch (Exception exception) when (BilibiliExceptionTranslation.Translate(exception, isStatusBlocking: true) is { } translated)
		{
			throw translated;
		}
	}

	private static async ValueTask<T> CallAsync<T>(ValueTask<T> request)
	{
		try
		{
			return await request;
		}
		catch (Exception exception) when (BilibiliExceptionTranslation.Translate(exception, isStatusBlocking: true) is { } translated)
		{
			throw translated;
		}
	}

	// 账号接口的 HTTP 412 不算风控拦截，和网络错误一样译成 LivePlatformUnavailableException，扫码登录轮询时当作网络波动重试
	private static async Task<T> CallAccountAsync<T>(Task<T> request)
	{
		try
		{
			return await request;
		}
		catch (Exception exception) when (BilibiliExceptionTranslation.Translate(exception, isStatusBlocking: false) is { } translated)
		{
			throw translated;
		}
	}

	private static async Task CallAccountAsync(Task request)
	{
		try
		{
			await request;
		}
		catch (Exception exception) when (BilibiliExceptionTranslation.Translate(exception, isStatusBlocking: false) is { } translated)
		{
			throw translated;
		}
	}
}
