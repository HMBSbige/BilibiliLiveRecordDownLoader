namespace BilibiliLiveRecordDownLoader.Domain.Danmaku;

public static class DanmakuRecordPolicy
{
	/// <summary><paramref name="time"/> 是相对弹幕文件开头的时间</summary>
	/// <returns>不写进弹幕文件的消息为 null</returns>
	public static DanmakuRecord? ToRecord(DanmakuMessage message, TimeSpan time, DanmakuProfile profile)
	{
		return message switch
		{
			DanmakuMessage.Comment comment => new DanmakuRecord.Comment(time, comment.Mode, comment.FontSize, comment.Color, comment.SentAt, comment.Sender.UserId, comment.Sender.Name, comment.Text, 0, comment.UserHash) { IsStorm = comment.IsStorm },
			DanmakuMessage.SuperChat superChat => profile.RecordSuperChats ? new DanmakuRecord.SuperChat(time, superChat.Sender.UserId, superChat.Sender.Name, superChat.Price, superChat.Duration, superChat.Message) { Id = superChat.Id } : null,
			DanmakuMessage.SuperChatDeleted deleted => profile.RecordSuperChats ? new DanmakuRecord.SuperChatDeletion(time, deleted.Ids) : null,
			DanmakuMessage.Gift gift => (profile.GiftMode, gift.PaidPrice) is (DanmakuGiftMode.All, _) or (DanmakuGiftMode.Paid, > 0) ? new DanmakuRecord.Gift(time, gift.Sender.UserId, gift.Sender.Name, gift.GiftName, gift.Count, gift.PaidPrice) : null,
			DanmakuMessage.GuardBought guard => profile.RecordGuards ? new DanmakuRecord.Guard(time, guard.Sender.UserId, guard.Sender.Name, guard.Level, guard.Count, guard.Price) { IsRenewal = guard.IsRenewal } : null,
			DanmakuMessage.LiveStarted or DanmakuMessage.LiveStopped or DanmakuMessage.RoomChanged or DanmakuMessage.Connected or DanmakuMessage.LoginNotice or DanmakuMessage.Raw => null
		};
	}
}
