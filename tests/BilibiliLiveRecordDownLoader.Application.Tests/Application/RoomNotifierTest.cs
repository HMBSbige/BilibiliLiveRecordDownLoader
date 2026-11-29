using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Application;

public sealed class RoomNotifierTest
{
	private const long RoomId = 12345;

	private static readonly Uri LiveRoomUri = new("https://live.bilibili.com/12345");

	[Test]
	[Arguments("title", "title")]
	[Arguments(null, "")]
	public async Task LiveStartShowsTheTitleWithTheRoomLinkAsync(string? title, string message)
	{
		RecordingNotifications notifications = new();

		new RoomNotifier(RoomId, notifications).ShowLiveStarted("streamer", title);

		IAppNotification sent = await Assert.That(notifications.Sent).HasSingleItem();

		using (Assert.Multiple())
		{
			await Assert.That(sent).IsEqualTo(new RoomNotification.LiveStarted(RoomId, "streamer", title));
			await Assert.That(notifications.Shown).IsEquivalentTo([new ShownNotification(AppLanguage.Current.LiveStarted.ToString("streamer"), message, AppNotificationType.Information, LiveRoomUri)], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task TitleChangeShowsTheNewTitleWithTheRoomLinkAsync()
	{
		RecordingNotifications notifications = new();

		new RoomNotifier(RoomId, notifications).ShowTitleChanged("streamer", "new title");

		IAppNotification sent = await Assert.That(notifications.Sent).HasSingleItem();

		using (Assert.Multiple())
		{
			await Assert.That(sent).IsEqualTo(new RoomNotification.TitleChanged(RoomId, "streamer", "new title"));
			await Assert.That(notifications.Shown).IsEquivalentTo([new ShownNotification(AppLanguage.Current.TitleChanged.ToString("streamer"), "new title", AppNotificationType.Information, LiveRoomUri)], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task StallIsShownAsAnErrorWithoutALinkAsync()
	{
		RecordingNotifications notifications = new();

		new RoomNotifier(RoomId, notifications).ShowRecordingStalled("streamer");

		IAppNotification sent = await Assert.That(notifications.Sent).HasSingleItem();

		using (Assert.Multiple())
		{
			await Assert.That(sent).IsEqualTo(new RoomNotification.RecordingStalled("streamer"));
			await Assert.That(notifications.Shown).IsEquivalentTo([new ShownNotification(AppLanguage.Current.RecordingStalled.ToString("streamer"), AppLanguage.Current.RecordingStalledMessage, AppNotificationType.Error, null)], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task WriteFailureShowsTheDisplayTextAsAnErrorWithoutALinkAsync()
	{
		RecordingNotifications notifications = new();
		RecordingWriteFailure failure = new RecordingWriteFailure.SystemError("disk full");

		new RoomNotifier(RoomId, notifications).ShowWriteFailed("streamer", new RecordingWriteException("message", failure, new IOException("inner")));

		IAppNotification sent = await Assert.That(notifications.Sent).HasSingleItem();

		using (Assert.Multiple())
		{
			await Assert.That(sent).IsEqualTo(new RoomNotification.WriteFailed("streamer", failure));
			await Assert.That(notifications.Shown).IsEquivalentTo([new ShownNotification(AppLanguage.Current.RecordingWriteFailed.ToString("streamer"), "disk full", AppNotificationType.Error, null)], CollectionOrdering.Matching);
		}
	}
}
