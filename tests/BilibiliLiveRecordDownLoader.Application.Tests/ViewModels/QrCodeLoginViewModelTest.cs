using BilibiliLiveRecordDownLoader.Application.Contracts.Accounts;
using BilibiliLiveRecordDownLoader.ViewModels.Dialogs;
using ReactiveUI.Primitives;
using System.Runtime.CompilerServices;

namespace BilibiliLiveRecordDownLoader.Application.Tests.ViewModels;

public sealed class QrCodeLoginViewModelTest
{
	[Test]
	public async Task FailureToCreateTheQrCodeStopsLoadingAndShowsTheReasonAsync()
	{
		ScriptedAccountAppService accounts = new(Task.FromException<QrCodeLoginTicketDto>(new TimeoutException("请求超时")), []);
		using QrCodeLoginViewModel dialog = new(accounts);

		dialog.OnOpened();

		using (Assert.Multiple())
		{
			await Assert.That(dialog.State).IsEqualTo(QrCodeLoginState.Expired);
			await Assert.That(dialog.IsLoadingQrCode).IsFalse();
			await Assert.That(dialog.QrCodeUrl).IsNull();
			await Assert.That(dialog.ErrorMessage).IsEqualTo("请求超时");
			await Assert.That(dialog.Result.IsCompleted).IsFalse();
		}
	}

	[Test]
	public async Task SucceededLoginClosesTheDialogAsync(CancellationToken cancellationToken)
	{
		ScriptedAccountAppService accounts = new([static () => QrCodeLoginState.WaitingForConfirm, static () => QrCodeLoginState.Succeeded]);
		using QrCodeLoginViewModel dialog = new(accounts);

		dialog.OnOpened();

		using (Assert.Multiple())
		{
			await Assert.That(await dialog.Result.WaitAsync(cancellationToken)).IsTrue();
			await Assert.That(dialog.State).IsEqualTo(QrCodeLoginState.Succeeded);
		}
	}

	[Test]
	public async Task ExpiredCodeIsShownWithoutClosingTheDialogAsync(CancellationToken cancellationToken)
	{
		ScriptedAccountAppService accounts = new([static () => QrCodeLoginState.WaitingForConfirm, static () => QrCodeLoginState.Expired]);
		using QrCodeLoginViewModel dialog = new(accounts);
		Task<QrCodeLoginState> expired = dialog.WhenChanged(static dialog => dialog.State).Keep(static state => state is QrCodeLoginState.Expired).FirstAsync(cancellationToken);

		dialog.OnOpened();
		await expired;

		using (Assert.Multiple())
		{
			await Assert.That(dialog.ErrorMessage).IsNull();
			await Assert.That(dialog.Result.IsCompleted).IsFalse();
		}
	}

	[Test]
	public async Task FailedPollingShowsTheCodeAsExpiredWithTheReasonAsync(CancellationToken cancellationToken)
	{
		ScriptedAccountAppService accounts = new([static () => QrCodeLoginState.WaitingForConfirm, static () => throw new LivePlatformUnavailableException("网络错误", new HttpRequestException())]);
		using QrCodeLoginViewModel dialog = new(accounts);
		Task<QrCodeLoginState> expired = dialog.WhenChanged(static dialog => dialog.State).Keep(static state => state is QrCodeLoginState.Expired).FirstAsync(cancellationToken);

		dialog.OnOpened();
		await expired;

		using (Assert.Multiple())
		{
			await Assert.That(dialog.ErrorMessage).IsEqualTo("网络错误");
			await Assert.That(dialog.Result.IsCompleted).IsFalse();
		}
	}

	private sealed class ScriptedAccountAppService(Task<QrCodeLoginTicketDto> ticket, IReadOnlyList<Func<QrCodeLoginState>> states) : IAccountAppService
	{
		public ScriptedAccountAppService(IReadOnlyList<Func<QrCodeLoginState>> states) : this(Task.FromResult(new QrCodeLoginTicketDto("https://example.com/qr", "key")), states)
		{
		}

		public Task<string?> GetCookieAsync(CancellationToken cancellationToken = default)
		{
			throw new NotSupportedException();
		}

		public Task SetCookieAsync(string? cookie, CancellationToken cancellationToken = default)
		{
			throw new NotSupportedException();
		}

		public Task<AccountStatus?> GetStatusAsync(CancellationToken cancellationToken = default)
		{
			throw new NotSupportedException();
		}

		public Task<CookieRenewal> RenewCookieAsync(CancellationToken cancellationToken = default)
		{
			throw new NotSupportedException();
		}

		public Task<QrCodeLoginTicketDto> CreateQrCodeLoginAsync(CancellationToken cancellationToken = default)
		{
			return ticket;
		}

		public async IAsyncEnumerable<QrCodeLoginState> WatchQrCodeLoginAsync(string key, [EnumeratorCancellation] CancellationToken cancellationToken = default)
		{
			foreach (Func<QrCodeLoginState> next in states)
			{
				await Task.Yield();
				yield return next();
			}
		}

		public Task LogoutAsync(CancellationToken cancellationToken = default)
		{
			throw new NotSupportedException();
		}
	}
}
