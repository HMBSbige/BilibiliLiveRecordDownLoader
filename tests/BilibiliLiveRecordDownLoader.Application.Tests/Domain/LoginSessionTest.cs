using BilibiliLiveRecordDownLoader.Domain.Accounts;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

public sealed class LoginSessionTest
{
	private const string Cookie = "SESSDATA=old; bili_jct=csrf";
	private const string RefreshToken = "token";

	private static readonly DateTimeOffset ExpiresAt = new(2027, 5, 18, 10, 0, 0, TimeSpan.Zero);
	private static readonly DateTimeOffset InferredExpiry = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
	private static readonly LoginSession Scanned = new(Cookie, RefreshToken, ExpiresAt);

	[Test]
	public async Task ManualCookieIsComparedWithTheCurrentOneAsync()
	{
		(string?, string?) compared = default;

		_ = Scanned.WithManualCookie("SESSDATA=other", (x, y) =>
		{
			compared = (x, y);
			return false;
		});

		await Assert.That(compared).IsEqualTo((Cookie, "SESSDATA=other"));
	}

	[Test]
	public async Task RenewalReplacesTheWholeSessionAndMergesTheCookieAsync()
	{
		LoginCredentials renewed = new("SESSDATA=new", "renewed", ExpiresAt.AddDays(180));

		bool isApplied = Scanned.TryApplyRenewal(RefreshToken, renewed, static (cookie, updates) => $"{cookie} | {updates}", out LoginSession? applied);

		using (Assert.Multiple())
		{
			await Assert.That(isApplied).IsTrue();
			await Assert.That(applied).IsEqualTo(new LoginSession($"{Cookie} | SESSDATA=new", "renewed", ExpiresAt.AddDays(180)));
		}
	}

	[Test]
	public async Task RecordedExpiryIsPreferredOverTheOneInferredFromTheCookieAsync()
	{
		await Assert.That(Scanned.GetExpiry(static _ => InferredExpiry)).IsEqualTo(ExpiresAt);
	}

	[Test]
	public async Task ExpiryIsInferredFromTheCookieWhenNotRecordedAsync()
	{
		string? inspected = null;

		DateTimeOffset? expiry = new LoginSession(Cookie, null, null).GetExpiry(cookie =>
		{
			inspected = cookie;
			return InferredExpiry;
		});

		using (Assert.Multiple())
		{
			await Assert.That(expiry).IsEqualTo(InferredExpiry);
			await Assert.That(inspected).IsEqualTo(Cookie);
		}
	}
}
