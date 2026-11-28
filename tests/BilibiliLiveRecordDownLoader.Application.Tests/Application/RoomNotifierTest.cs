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

		await Assert.That(notifications.Shown).IsEquivalentTo([new ShownNotification(AppLanguage.Current.LiveStarted.ToString("streamer"), message, AppNotificationType.Information, LiveRoomUri)], CollectionOrdering.Matching);
	}

	[Test]
	public async Task TitleChangeShowsTheNewTitleWithTheRoomLinkAsync()
	{
		RecordingNotifications notifications = new();

		new RoomNotifier(RoomId, notifications).ShowTitleChanged("streamer", "new title");

		await Assert.That(notifications.Shown).IsEquivalentTo([new ShownNotification(AppLanguage.Current.TitleChanged.ToString("streamer"), "new title", AppNotificationType.Information, LiveRoomUri)], CollectionOrdering.Matching);
	}

	[Test]
	public async Task StallIsShownAsAnErrorWithoutALinkAsync()
	{
		RecordingNotifications notifications = new();

		new RoomNotifier(RoomId, notifications).ShowRecordingStalled("streamer");

		await Assert.That(notifications.Shown).IsEquivalentTo([new ShownNotification(AppLanguage.Current.RecordingStalled.ToString("streamer"), AppLanguage.Current.RecordingStalledMessage, AppNotificationType.Error, null)], CollectionOrdering.Matching);
	}

	[Test]
	public async Task WriteFailureShowsTheDisplayTextAsAnErrorWithoutALinkAsync()
	{
		RecordingNotifications notifications = new();

		new RoomNotifier(RoomId, notifications).ShowWriteFailed("streamer", new RecordingWriteException("message", new RecordingWriteFailure.SystemError("disk full"), new IOException("inner")));

		await Assert.That(notifications.Shown).IsEquivalentTo([new ShownNotification(AppLanguage.Current.RecordingWriteFailed.ToString("streamer"), "disk full", AppNotificationType.Error, null)], CollectionOrdering.Matching);
	}
}
