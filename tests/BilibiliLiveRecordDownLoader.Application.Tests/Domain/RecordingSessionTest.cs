namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

public sealed class RecordingSessionTest
{
	[Test]
	public async Task RestrictionIsReportedOnlyWhenItChangesAsync()
	{
		RecordingSession session = new(TimeProvider.System, static () => { });
		bool unrestricted = session.TryUpdateRestriction(null);
		bool first = session.TryUpdateRestriction(new QualityRestriction.NotLoggedIn(StreamQuality.Original));
		bool same = session.TryUpdateRestriction(new QualityRestriction.NotLoggedIn(StreamQuality.Original));
		bool other = session.TryUpdateRestriction(new QualityRestriction.LoginMayHaveExpired(StreamQuality.Original));

		using (Assert.Multiple())
		{
			await Assert.That(unrestricted).IsFalse();
			await Assert.That(first).IsTrue();
			await Assert.That(same).IsFalse();
			await Assert.That(other).IsTrue();
		}
	}

	// Windows 上的文件名不分大小写
	[Test]
	public async Task StemIsReservedOnlyOnceIgnoringCaseAsync()
	{
		RecordingSession session = new(TimeProvider.System, static () => { });
		bool first = session.TryReserveStem("1/20260101_080000_Title");
		bool same = session.TryReserveStem("1/20260101_080000_Title");
		bool otherCase = session.TryReserveStem("1/20260101_080000_TITLE");
		bool next = session.TryReserveStem("1/20260101_080000_Title_1");

		await Assert.That((first, same, otherCase, next)).IsEqualTo((true, false, false, true));
	}
}
