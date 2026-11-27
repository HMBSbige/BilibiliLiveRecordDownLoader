namespace BilibiliLiveRecordDownLoader.Application.Danmaku;

internal static class DanmakuDtoMapper
{
	public static DanmakuEntryDto? ToEntry(DanmakuMessage message)
	{
		return message switch
		{
			DanmakuMessage.Comment comment => new DanmakuEntryDto.Comment(ToDto(comment.Sender), comment.Text, comment.IsStorm),
			DanmakuMessage.SuperChat superChat => new DanmakuEntryDto.SuperChat(superChat.Id, ToDto(superChat.Sender), superChat.Message, superChat.Price),
			DanmakuMessage.SuperChatDeleted deleted => new DanmakuEntryDto.SuperChatDeletion(deleted.Ids),
			DanmakuMessage.Gift gift => new DanmakuEntryDto.Gift(ToDto(gift.Sender), gift.GiftName, gift.Count, gift.PaidPrice),
			DanmakuMessage.GuardBought guard => new DanmakuEntryDto.Guard(ToDto(guard.Sender), guard.Level, guard.Count, guard.Price, guard.IsRenewal),
			DanmakuMessage.LiveStarted or DanmakuMessage.LiveStopped or DanmakuMessage.RoomChanged or DanmakuMessage.Connected or DanmakuMessage.LoginNotice or DanmakuMessage.Raw => null
		};
	}

	public static DanmakuFileEntryDto ToFileEntry(DanmakuRecord record)
	{
		DanmakuEntryDto entry = record switch
		{
			DanmakuRecord.Comment comment => new DanmakuEntryDto.Comment(Sender(comment.Uid, comment.User), comment.Text, comment.IsStorm),
			DanmakuRecord.SuperChat superChat => new DanmakuEntryDto.SuperChat(superChat.Id, Sender(superChat.Uid, superChat.User), superChat.Text, superChat.Price),
			DanmakuRecord.SuperChatDeletion deletion => new DanmakuEntryDto.SuperChatDeletion(deletion.Ids),
			DanmakuRecord.Gift gift => new DanmakuEntryDto.Gift(Sender(gift.Uid, gift.User), gift.Name, gift.Count, gift.Price),
			DanmakuRecord.Guard guard => new DanmakuEntryDto.Guard(Sender(guard.Uid, guard.User), guard.Level, guard.Count, guard.Price, guard.IsRenewal),
			DanmakuRecord.TitleChange title => new DanmakuEntryDto.TitleChange(title.Title),
			DanmakuRecord.Gap gap => new DanmakuEntryDto.Gap(gap.End),
			DanmakuRecord.Connection connection => new DanmakuEntryDto.Connection(connection.Anonymous, connection.Masked)
		};

		return new DanmakuFileEntryDto(record.Time, entry);
	}

	public static DanmakuHighlightDto ToDto(DanmakuHighlight highlight)
	{
		return new DanmakuHighlightDto(highlight.Start, highlight.Peak, highlight.End, highlight.Phrase);
	}

	private static DanmakuSenderDto Sender(long uid, string name)
	{
		return new DanmakuSenderDto(uid, name, GuardLevel.None, null);
	}

	private static DanmakuSenderDto ToDto(DanmakuSender sender)
	{
		return new DanmakuSenderDto(sender.UserId, sender.Name, sender.GuardLevel, sender.Medal is { } medal ? new DanmakuMedalDto(medal.Level, medal.Name, medal.Color, medal.IsLit) : null);
	}
}
