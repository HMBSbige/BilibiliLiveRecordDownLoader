using BilibiliLive;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.Infrastructure.Bilibili;
using System.Net;
using System.Text.Json;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Infrastructure;

public sealed class BilibiliExceptionTranslationTest
{
	public static IEnumerable<Func<(Exception Failure, bool IsStatusBlocking)>> UnavailableCases()
	{
		foreach (bool isStatusBlocking in (bool[])[true, false])
		{
			yield return () => (new HttpRequestException("No such host is known."), isStatusBlocking);
			yield return () => (new HttpRequestException("Service Unavailable", null, HttpStatusCode.ServiceUnavailable), isStatusBlocking);
			yield return () => (new IOException("The response ended prematurely."), isStatusBlocking);
			yield return () => (new JsonException("'<' is an invalid start of a value."), isStatusBlocking);
			yield return () => (new FormatException("The playlist has no #EXTM3U tag."), isStatusBlocking);
		}
	}

	[Test]
	[MethodDataSource(nameof(UnavailableCases))]
	public async Task UnreachablePlatformAndUnreadableAnswersBecomeUnavailableAsync(Exception failure, bool isStatusBlocking)
	{
		Exception? translated = BilibiliExceptionTranslation.Translate(failure, isStatusBlocking);

		using (Assert.Multiple())
		{
			await Assert.That(translated).IsTypeOf<LivePlatformUnavailableException>();
			await Assert.That(translated?.Message).IsEqualTo(failure.Message);
			await Assert.That(translated?.InnerException).IsSameReferenceAs(failure);
		}
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task PreconditionFailedIsBlockedOnlyWhereItMeansRiskControlAsync(bool isStatusBlocking)
	{
		HttpRequestException failure = new("Precondition Failed", null, HttpStatusCode.PreconditionFailed);

		Exception? translated = BilibiliExceptionTranslation.Translate(failure, isStatusBlocking);

		using (Assert.Multiple())
		{
			if (isStatusBlocking)
			{
				await Assert.That(translated).IsTypeOf<LivePlatformException>().And.Member(static e => e.Error, static error => error.IsEqualTo(LivePlatformError.Blocked));
			}
			else
			{
				await Assert.That(translated).IsTypeOf<LivePlatformUnavailableException>();
			}

			await Assert.That(translated?.Message).IsEqualTo(failure.Message);
			await Assert.That(translated?.InnerException).IsSameReferenceAs(failure);
		}
	}

	[Test]
	[Arguments(BilibiliApiException.NotLoggedInCode, LivePlatformError.NotLoggedIn)]
	[Arguments(BilibiliApiException.RoomNotFoundCode, LivePlatformError.RoomNotFound)]
	[Arguments(BilibiliApiException.RiskControlCode, LivePlatformError.Blocked)]
	[Arguments(-400L, LivePlatformError.Other)]
	public async Task RejectionsByThePlatformKeepTheirCodeAsync(long code, LivePlatformError error)
	{
		BilibiliApiException failure = new("拒绝", code);

		Exception? translated = BilibiliExceptionTranslation.Translate(failure, isStatusBlocking: false);

		using (Assert.Multiple())
		{
			await Assert.That(translated is LivePlatformException platform ? (platform.Error, platform.Code) : default((LivePlatformError, long)?)).IsEqualTo((error, code));
			await Assert.That(translated?.Message).IsEqualTo(failure.Message);
			await Assert.That(translated?.InnerException).IsSameReferenceAs(failure);
		}
	}

	[Test]
	public async Task HttpClientTimeoutBecomesATimeoutAsync()
	{
		TaskCanceledException failure = new("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException());

		Exception? translated = BilibiliExceptionTranslation.Translate(failure, isStatusBlocking: true);

		using (Assert.Multiple())
		{
			await Assert.That(translated).IsTypeOf<TimeoutException>();
			await Assert.That(translated?.Message).IsEqualTo(AppLanguage.Current.RequestTimedOut);
			await Assert.That(translated?.InnerException).IsSameReferenceAs(failure);
		}
	}

	[Test]
	public async Task CancellationAndUnrelatedFailuresAreNotTranslatedAsync()
	{
		using (Assert.Multiple())
		{
			await Assert.That(BilibiliExceptionTranslation.Translate(new TaskCanceledException(), isStatusBlocking: true)).IsNull();
			await Assert.That(BilibiliExceptionTranslation.Translate(new InvalidOperationException(), isStatusBlocking: true)).IsNull();
		}
	}
}
