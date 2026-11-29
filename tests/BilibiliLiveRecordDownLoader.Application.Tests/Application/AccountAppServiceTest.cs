using BilibiliLive;
using BilibiliLiveRecordDownLoader.Application.Accounts;
using BilibiliLiveRecordDownLoader.Application.Contracts.Accounts;
using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Domain.Accounts;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.Infrastructure.Bilibili;
using BilibiliLiveRecordDownLoader.ViewModels.Dialogs;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Application;

public sealed class AccountAppServiceTest
{
	private const string Cookie = "buvid3=B; SESSDATA=old; bili_jct=oldcsrf; DedeUserID=1";
	private const string CookieInfoPath = "/x/passport-login/web/cookie/info";
	private const string CorrespondPath = "/correspond/1/";
	private const string RefreshPath = "/x/passport-login/web/cookie/refresh";
	private const string ConfirmPath = "/x/passport-login/web/confirm/refresh";
	private const string LogoutPath = "/login/exit/v2";

	private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
	private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");

	private static readonly DateTimeOffset Now = new(2026, 11, 24, 0, 0, 0, TimeSpan.Zero);
	private static readonly DateTimeOffset RenewedExpiry = new(2027, 5, 18, 10, 0, 0, TimeSpan.Zero);
	private static readonly Func<QrCodeLoginResult> NetworkError = static () => throw Unavailable("offline");

	public static IEnumerable<Func<(string Path, Func<HttpResponseMessage> Response, CookieRenewal Expected)>> RenewalFailures()
	{
		yield return static () => (CookieInfoPath, static () => Json("""{"code":-101,"message":"账号未登录"}"""), CookieRenewal.LoginExpired);
		yield return static () => (RefreshPath, static () => Json("""{"code":86095,"message":"refresh_csrf 错误或 refresh_token 与 cookie 不匹配"}"""), CookieRenewal.LoginExpired);
		yield return static () => (RefreshPath, static () => Json("""{"code":-111,"message":"csrf 校验失败"}"""), CookieRenewal.Failed);
		yield return static () => (CorrespondPath, static () => new HttpResponseMessage(HttpStatusCode.NotFound), CookieRenewal.Failed);
		yield return static () => (CorrespondPath, static () => Html("<html><body></body></html>"), CookieRenewal.Failed);
		yield return static () => (CookieInfoPath, static () => throw new HttpRequestException("offline"), CookieRenewal.Failed);
	}

	[Test]
	public async Task RequestTimeoutIsReportedAsATimeoutAsync(CancellationToken cancellationToken)
	{
		using HttpClient httpClient = new(new HangingHandler());
		httpClient.Timeout = TimeSpan.FromMilliseconds(100);
		AccountAppService accounts = Create(httpClient, new FakeConfigManager());

		await Assert.ThrowsAsync<TimeoutException>(() => accounts.GetStatusAsync(cancellationToken)).WithMessage(AppLanguage.Current.RequestTimedOut);
	}

	[Test]
	public async Task QrCodeRequestTimeoutIsReportedWithItsReasonAsync(CancellationToken cancellationToken)
	{
		using HttpClient httpClient = new(new HangingHandler());
		httpClient.Timeout = TimeSpan.FromMilliseconds(100);
		AccountAppService accounts = Create(httpClient, new FakeConfigManager());

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => accounts.CreateQrCodeLoginAsync(cancellationToken)).WithMessage(AppLanguage.Current.RequestTimedOut);

		using (Assert.Multiple())
		{
			await Assert.That(exception?.Failure).IsEqualTo(new RequestFailure.TimedOut());
			await Assert.That(exception?.InnerException).IsTypeOf<TimeoutException>().And.Member(static timeout => timeout.Message, static message => message.IsEqualTo(AppLanguage.Current.RequestTimedOut));
		}
	}

	// 语言是进程级的；期望文本要在切换之后再取
	[Test]
	[NotInParallel]
	public async Task QrCodeRequestTimeoutFollowsALanguageSwitchInTheLoginDialogAsync(CancellationToken cancellationToken)
	{
		using AppLanguageScope language = new(English, English);
		using HttpClient httpClient = new(new HangingHandler());
		httpClient.Timeout = TimeSpan.FromMilliseconds(100);
		using QrCodeLoginViewModel dialog = new(Create(httpClient, new FakeConfigManager()));
		dialog.OnOpened();
		await TestWait.UntilAsync(() => dialog.ErrorMessage is not null, "creating the QR code times out", cancellationToken);
		string? before = dialog.ErrorMessage;
		string expectedBefore = AppLanguage.Current.RequestTimedOut;

		AppLanguage.SetCurrent(Chinese, Chinese);

		using (Assert.Multiple())
		{
			await Assert.That(before).IsEqualTo(expectedBefore);
			await Assert.That(dialog.ErrorMessage).IsEqualTo(AppLanguage.Current.RequestTimedOut).And.IsNotEqualTo(expectedBefore);
		}
	}

	[Test]
	public async Task CancellationIsNotReportedAsATimeoutAsync()
	{
		using HttpClient httpClient = new(new HangingHandler());
		AccountAppService accounts = Create(httpClient, new FakeConfigManager());
		using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(100));

		await Assert.ThrowsAsync<OperationCanceledException>(() => accounts.GetStatusAsync(cancellation.Token));
	}

	// 账号接口的 HTTP 412 不算风控拦截，扫码轮询把它当作网络波动重试
	[Test]
	public async Task RejectedQrCodePollIsRetriedAsAnUnavailablePlatformAsync(CancellationToken cancellationToken)
	{
		FakeBilibiliHandler handler = new(static _ => new HttpResponseMessage(HttpStatusCode.PreconditionFailed));
		using HttpClient httpClient = new(handler);
		FakeTimeProvider time = new(Now);
		AccountAppService accounts = Create(httpClient, new FakeConfigManager(), time);

		LivePlatformUnavailableException? exception = await Assert.ThrowsAsync<LivePlatformUnavailableException>(() => WatchAsync(accounts, time, cancellationToken));

		using (Assert.Multiple())
		{
			await Assert.That(exception?.InnerException).IsTypeOf<HttpRequestException>();
			await Assert.That(handler.Paths.Count).IsEqualTo(AccountAppService.MaxConsecutivePollFailures);
		}
	}

	[Test]
	public async Task SucceededLoginSavesTheCookieWithItsRefreshTokenAndExpiryAtOnceAsync(CancellationToken cancellationToken)
	{
		using HttpClient httpClient = new(new FakeBilibiliHandler(static _ =>
		{
			HttpResponseMessage response = Json("""{"code":0,"message":"0","ttl":1,"data":{"url":"","refresh_token":"r","timestamp":1,"code":0,"message":""}}""");
			response.Headers.TryAddWithoutValidation("Set-Cookie", "SESSDATA=s; Path=/; Domain=bilibili.com; Expires=Tue, 18 May 2027 10:00:00 GMT; HttpOnly");
			return response;
		}));
		FakeConfigManager configManager = new();
		FakeTimeProvider time = new(Now);
		AccountAppService accounts = Create(httpClient, configManager, time);

		List<QrCodeLoginState> states = await WatchAsync(accounts, time, cancellationToken);
		AppConfig config = configManager.LoadedConfig;

		await Assert.That((states.Single(), config.Cookie, config.RefreshToken, config.CookieExpiresAt, configManager.UpdateCount)).IsEqualTo((QrCodeLoginState.Succeeded, "SESSDATA=s", "r", RenewedExpiry, 1));
	}

	[Test]
	[Arguments(0)]
	[Arguments(-111)]
	public async Task RenewedCookieIsConfirmedOnlyAfterItIsSavedAsync(int confirmCode, CancellationToken cancellationToken)
	{
		FakeConfigManager configManager = new(ScannedLogin(Now.AddDays(100)));
		int savesBeforeConfirm = -1;
		FakeBilibiliHandler handler = new(path =>
		{
			if (path is not ConfirmPath)
			{
				return Respond(path);
			}

			savesBeforeConfirm = configManager.SaveCount;
			return Json(string.Create(CultureInfo.InvariantCulture, $$"""{"code":{{confirmCode}},"message":""}"""));
		});
		using HttpClient httpClient = new(handler);

		CookieRenewal renewal = await Create(httpClient, configManager).RenewCookieAsync(cancellationToken);
		AppConfig config = configManager.LoadedConfig;

		using (Assert.Multiple())
		{
			await Assert.That(renewal).IsEqualTo(CookieRenewal.Renewed);
			await Assert.That(savesBeforeConfirm).IsEqualTo(1);
			await Assert.That(handler.ContentOf(ConfirmPath)).IsEqualTo("csrf=newcsrf&refresh_token=oldtoken");
			await Assert.That((config.Cookie, config.RefreshToken, config.CookieExpiresAt)).IsEqualTo(("buvid3=B; SESSDATA=new; bili_jct=newcsrf; DedeUserID=1; sid=s", "newtoken", RenewedExpiry));
		}
	}

	[Test]
	public async Task RenewedCookieIsNotConfirmedWhenSavingFailsAsync(CancellationToken cancellationToken)
	{
		FakeConfigManager configManager = new(ScannedLogin(Now.AddDays(100))) { SaveFailure = new IOException("disk full") };
		FakeBilibiliHandler handler = new(Respond);
		using HttpClient httpClient = new(handler);

		CookieRenewal renewal = await Create(httpClient, configManager).RenewCookieAsync(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(renewal).IsEqualTo(CookieRenewal.Failed);
			await Assert.That(handler.Paths).Contains(RefreshPath).And.DoesNotContain(ConfirmPath);
		}
	}

	[Test]
	[MethodDataSource(nameof(RenewalFailures))]
	public async Task OnlyRejectedLoginsDiscardTheRefreshTokenAsync(string failingPath, Func<HttpResponseMessage> failure, CookieRenewal expected, CancellationToken cancellationToken)
	{
		FakeConfigManager configManager = new(ScannedLogin(Now.AddDays(100)));
		using HttpClient httpClient = new(new FakeBilibiliHandler(path => path == failingPath ? failure() : Respond(path)));

		CookieRenewal renewal = await Create(httpClient, configManager).RenewCookieAsync(cancellationToken);
		AppConfig config = configManager.LoadedConfig;

		await Assert.That((renewal, config.RefreshToken, config.Cookie)).IsEqualTo((expected, expected is CookieRenewal.LoginExpired ? null : "oldtoken", Cookie));
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task LoginChangedDuringRenewalIsLeftAloneAsync(bool isRejected, CancellationToken cancellationToken)
	{
		FakeConfigManager configManager = new(ScannedLogin(Now.AddDays(100)));
		FakeBilibiliHandler handler = new(async path =>
		{
			if (path is not CookieInfoPath)
			{
				return Respond(path);
			}

			// 续期期间重新扫码登录
			await configManager.UpdateAsync(static current => current with { RefreshToken = "rescanned" }, cancellationToken);
			return isRejected ? Json("""{"code":-101,"message":"账号未登录"}""") : CookieInfo(refresh: true);
		});
		using HttpClient httpClient = new(handler);

		CookieRenewal renewal = await Create(httpClient, configManager).RenewCookieAsync(cancellationToken);
		AppConfig config = configManager.LoadedConfig;

		using (Assert.Multiple())
		{
			await Assert.That((renewal, config.Cookie, config.RefreshToken, config.CookieExpiresAt)).IsEqualTo((CookieRenewal.Skipped, Cookie, "rescanned", Now.AddDays(100)));
			await Assert.That(handler.Paths).DoesNotContain(ConfirmPath);
		}
	}

	[Test]
	public async Task LogoutDuringRenewalLogsOutTheRenewedSessionAsync(CancellationToken cancellationToken)
	{
		FakeConfigManager configManager = new(ScannedLogin(Now.AddDays(100)));
		TaskCompletionSource refreshSent = new(TaskCreationOptions.RunContinuationsAsynchronously);
		TaskCompletionSource refreshReleased = new(TaskCreationOptions.RunContinuationsAsynchronously);
		FakeBilibiliHandler handler = new(async path =>
		{
			if (path is RefreshPath)
			{
				refreshSent.SetResult();
				await refreshReleased.Task;
			}

			return Respond(path);
		});
		using HttpClient httpClient = new(handler);
		AccountAppService accounts = Create(httpClient, configManager);

		Task renewal = accounts.RenewCookieAsync(cancellationToken);
		await refreshSent.Task;
		Task logout = accounts.LogoutAsync(cancellationToken);
		refreshReleased.SetResult();
		await Task.WhenAll(renewal, logout);
		AppConfig config = configManager.LoadedConfig;

		using (Assert.Multiple())
		{
			await Assert.That(handler.ContentOf(LogoutPath)).IsEqualTo("biliCSRF=newcsrf");
			await Assert.That((config.Cookie, config.RefreshToken, config.CookieExpiresAt)).IsEqualTo((null, null, null));
		}
	}

	[Test]
	[Arguments(3, true)]
	[Arguments(30, false)]
	public async Task CookieCloseToExpiryIsRenewedEvenIfTheServerDoesNotAskAsync(int daysLeft, bool isRenewed, CancellationToken cancellationToken)
	{
		FakeBilibiliHandler handler = new(static path => path is CookieInfoPath ? CookieInfo(refresh: false) : Respond(path));
		using HttpClient httpClient = new(handler);

		CookieRenewal renewal = await Create(httpClient, new FakeConfigManager(ScannedLogin(Now.AddDays(daysLeft)))).RenewCookieAsync(cancellationToken);

		await Assert.That((renewal, handler.Paths.Contains(RefreshPath))).IsEqualTo((isRenewed ? CookieRenewal.Renewed : CookieRenewal.Skipped, isRenewed));
	}

	[Test]
	[Arguments(false, "oldtoken")]
	[Arguments(true, null)]
	public async Task NoRequestIsSentWhenRenewalIsOffOrTheCookieWasNotScannedAsync(bool autoRenew, string? refreshToken, CancellationToken cancellationToken)
	{
		AppConfig config = ScannedLogin(Now.AddDays(3)) with
		{
			AutoRenewCookie = autoRenew,
			RefreshToken = refreshToken
		};
		FakeBilibiliHandler handler = new(Respond);
		using HttpClient httpClient = new(handler);

		CookieRenewal renewal = await Create(httpClient, new FakeConfigManager(config)).RenewCookieAsync(cancellationToken);

		await Assert.That((renewal, handler.Paths.Count)).IsEqualTo((CookieRenewal.Skipped, 0));
	}

	[Test]
	[Arguments("buvid3=C; SESSDATA=old; bili_jct=oldcsrf; DedeUserID=1", true)]
	[Arguments("buvid3=B; SESSDATA=other; bili_jct=oldcsrf; DedeUserID=1", false)]
	public async Task EditedCookieKeepsTheRefreshTokenOnlyForTheSameSessionAsync(string cookie, bool isKept, CancellationToken cancellationToken)
	{
		FakeConfigManager configManager = new(ScannedLogin(Now.AddDays(100)));
		using HttpClient httpClient = new(new FakeBilibiliHandler(Respond));

		await Create(httpClient, configManager).SetCookieAsync(cookie, cancellationToken);
		AppConfig config = configManager.LoadedConfig;

		await Assert.That((config.Cookie, config.RefreshToken, config.CookieExpiresAt)).IsEqualTo((cookie, isKept ? "oldtoken" : null, isKept ? Now.AddDays(100) : null));
	}

	[Test]
	[Arguments("oldtoken", true)]
	[Arguments(null, false)]
	public async Task LogoutAlwaysClearsTheLoginButOnlyLogsOutScannedSessionsOnTheServerAsync(string? refreshToken, bool isLoggedOutOnServer, CancellationToken cancellationToken)
	{
		FakeConfigManager configManager = new(ScannedLogin(Now.AddDays(100)) with { RefreshToken = refreshToken });
		// Cookie 已经失效时退出接口返回登录页
		FakeBilibiliHandler handler = new(static _ => Html("<!DOCTYPE html><html><body>登录</body></html>"));
		using HttpClient httpClient = new(handler);

		await Create(httpClient, configManager).LogoutAsync(cancellationToken);
		AppConfig config = configManager.LoadedConfig;

		using (Assert.Multiple())
		{
			await Assert.That((config.Cookie, config.RefreshToken, config.CookieExpiresAt)).IsEqualTo((null, null, null));
			await Assert.That(handler.ContentOf(LogoutPath)).IsEqualTo(isLoggedOutOnServer ? "biliCSRF=oldcsrf" : null);
		}
	}

	[Test]
	public async Task PollFailuresBelowTheLimitAreRetriedUntilTheLoginSucceedsAsync(CancellationToken cancellationToken)
	{
		const int tolerated = AccountAppService.MaxConsecutivePollFailures - 1;
		ScriptedAccountApi accountApi = new
		([
			static () => throw new TimeoutException(),
			.. Enumerable.Repeat(NetworkError, tolerated - 1),
			static () => new QrCodeLoginResult.WaitingForConfirm(),
			.. Enumerable.Repeat(NetworkError, tolerated),
			static () => new QrCodeLoginResult.Succeeded(new LoginCredentials("SESSDATA=s", "r", RenewedExpiry))
		]);
		FakeTimeProvider time = new(Now);
		AccountAppService accounts = new(accountApi, new FakeConfigManager(), time, NullLogger<AccountAppService>.Instance);

		List<QrCodeLoginState> states = await WatchAsync(accounts, time, cancellationToken);

		await Assert.That(states).IsEquivalentTo([QrCodeLoginState.WaitingForConfirm, QrCodeLoginState.Succeeded], CollectionOrdering.Matching);
	}

	[Test]
	public async Task TooManyConsecutivePollFailuresEndTheLoginWithTheLastFailureAsync(CancellationToken cancellationToken)
	{
		ScriptedAccountApi accountApi = new([.. Enumerable.Range(1, AccountAppService.MaxConsecutivePollFailures).Select(static attempt => (Func<QrCodeLoginResult>)(() => throw Unavailable(attempt.ToString(CultureInfo.InvariantCulture))))]);
		FakeTimeProvider time = new(Now);
		AccountAppService accounts = new(accountApi, new FakeConfigManager(), time, NullLogger<AccountAppService>.Instance);

		await Assert.ThrowsAsync<LivePlatformUnavailableException>(() => WatchAsync(accounts, time, cancellationToken)).WithMessage(AccountAppService.MaxConsecutivePollFailures.ToString(CultureInfo.InvariantCulture));
	}

	[Test]
	public async Task TooManyConsecutivePollTimeoutsEndTheLoginWithTheReasonOfTheLastOneAsync(CancellationToken cancellationToken)
	{
		ScriptedAccountApi accountApi = new([.. Enumerable.Range(1, AccountAppService.MaxConsecutivePollFailures).Select(static attempt => (Func<QrCodeLoginResult>)(() => throw new TimeoutException(attempt.ToString(CultureInfo.InvariantCulture))))]);
		FakeTimeProvider time = new(Now);
		AccountAppService accounts = new(accountApi, new FakeConfigManager(), time, NullLogger<AccountAppService>.Instance);

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => WatchAsync(accounts, time, cancellationToken)).WithMessage(AppLanguage.Current.RequestTimedOut);

		using (Assert.Multiple())
		{
			await Assert.That(exception?.Failure).IsEqualTo(new RequestFailure.TimedOut());
			await Assert.That(exception?.InnerException).IsTypeOf<TimeoutException>().And.Member(static timeout => timeout.Message, static message => message.IsEqualTo(AccountAppService.MaxConsecutivePollFailures.ToString(CultureInfo.InvariantCulture)));
		}
	}

	private static LivePlatformUnavailableException Unavailable(string message)
	{
		return new LivePlatformUnavailableException(message, new HttpRequestException(message));
	}

	// 不知道轮询的定时器何时建好，所以一直推进
	private static async Task<List<QrCodeLoginState>> WatchAsync(AccountAppService accounts, FakeTimeProvider time, CancellationToken cancellationToken)
	{
		Task<List<QrCodeLoginState>> watching = accounts.WatchQrCodeLoginAsync("key", cancellationToken).ToListAsync(cancellationToken).AsTask();
		await TestWait.UntilAsync(() =>
		{
			time.Advance(AccountAppService.PollInterval);
			return watching.IsCompleted;
		}, "the QR code login ends", cancellationToken);
		return await watching;
	}

	private static AccountAppService Create(HttpClient httpClient, FakeConfigManager configManager, FakeTimeProvider? time = null)
	{
		return new AccountAppService(new BilibiliLivePlatform(new BilibiliApiClient(httpClient)), configManager, time ?? new FakeTimeProvider(Now), NullLogger<AccountAppService>.Instance);
	}

	private static AppConfig ScannedLogin(DateTimeOffset expiresAt)
	{
		return AppConfig.CreateDefault() with
		{
			Cookie = Cookie,
			RefreshToken = "oldtoken",
			CookieExpiresAt = expiresAt
		};
	}

	private static HttpResponseMessage Respond(string path)
	{
		switch (path)
		{
			case CookieInfoPath:
			{
				return CookieInfo(refresh: true);
			}
			case CorrespondPath:
			{
				return Html("""<div id="1-name">refreshcsrf</div>""");
			}
			case RefreshPath:
			{
				HttpResponseMessage response = Json("""{"code":0,"message":"0","ttl":1,"data":{"status":0,"message":"","refresh_token":"newtoken"}}""");
				response.Headers.TryAddWithoutValidation("Set-Cookie", "SESSDATA=new; Path=/; Domain=bilibili.com; Expires=Tue, 18 May 2027 10:00:00 GMT; HttpOnly; Secure");
				response.Headers.TryAddWithoutValidation("Set-Cookie", "bili_jct=newcsrf; Path=/; Domain=bilibili.com");
				response.Headers.TryAddWithoutValidation("Set-Cookie", "DedeUserID=1; Path=/; Domain=bilibili.com");
				response.Headers.TryAddWithoutValidation("Set-Cookie", "sid=s; Path=/; Domain=bilibili.com");
				return response;
			}
			case ConfirmPath:
			{
				return Json("""{"code":0,"message":"0","ttl":1}""");
			}
			default:
			{
				return new HttpResponseMessage(HttpStatusCode.NotFound);
			}
		}
	}

	private static HttpResponseMessage CookieInfo(bool refresh)
	{
		return Json(refresh ? """{"code":0,"data":{"refresh":true,"timestamp":1795000000000}}""" : """{"code":0,"data":{"refresh":false,"timestamp":1795000000000}}""");
	}

	private static HttpResponseMessage Json(string json)
	{
		return new HttpResponseMessage { Content = new StringContent(json, Encoding.UTF8, "application/json") };
	}

	private static HttpResponseMessage Html(string html)
	{
		return new HttpResponseMessage { Content = new StringContent(html, Encoding.UTF8, "text/html") };
	}

	// correspond 的路径每次都不同，按前缀归到一起
	private sealed class FakeBilibiliHandler(Func<string, ValueTask<HttpResponseMessage>> respond) : HttpMessageHandler
	{
		private readonly ConcurrentQueue<(string Path, string? Content)> _requests = new();

		public FakeBilibiliHandler(Func<string, HttpResponseMessage> respond) : this(path => ValueTask.FromResult(respond(path)))
		{
		}

		public IReadOnlyList<string> Paths => [.. _requests.Select(static request => request.Path)];

		public string? ContentOf(string path)
		{
			return _requests.FirstOrDefault(request => request.Path == path).Content;
		}

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			string path = request.RequestUri?.AbsolutePath ?? string.Empty;
			path = path.StartsWith(CorrespondPath, StringComparison.Ordinal) ? CorrespondPath : path;
			_requests.Enqueue((path, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
			return await respond(path);
		}
	}

	private sealed class ScriptedAccountApi(IReadOnlyList<Func<QrCodeLoginResult>> polls) : ILiveAccountApi
	{
		private int _next;

		public async Task<QrCodeLoginResult> PollQrCodeLoginAsync(string key, CancellationToken cancellationToken)
		{
			await Task.Yield();
			return polls[_next++]();
		}

		public Task<LiveAccount?> GetCurrentUserAsync(CancellationToken cancellationToken)
		{
			throw new NotSupportedException();
		}

		public Task<QrCodeLoginTicket> CreateQrCodeLoginAsync(CancellationToken cancellationToken)
		{
			throw new NotSupportedException();
		}

		public Task<CookieRefreshInfo> GetCookieRefreshInfoAsync(string cookie, CancellationToken cancellationToken)
		{
			throw new NotSupportedException();
		}

		public Task<LoginCredentials> RefreshCookieAsync(string cookie, string refreshToken, CookieRefreshInfo info, CancellationToken cancellationToken)
		{
			throw new NotSupportedException();
		}

		public Task ConfirmCookieRefreshAsync(string cookie, string previousRefreshToken, CancellationToken cancellationToken)
		{
			throw new NotSupportedException();
		}

		public Task LogoutAsync(string cookie, CancellationToken cancellationToken)
		{
			throw new NotSupportedException();
		}

		public bool IsSameSession(string? x, string? y)
		{
			throw new NotSupportedException();
		}

		public string MergeCookie(string? cookie, string updates)
		{
			throw new NotSupportedException();
		}

		public DateTimeOffset? GetSessionExpiry(string? cookie)
		{
			throw new NotSupportedException();
		}
	}
}
