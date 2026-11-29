namespace BilibiliLiveRecordDownLoader.Application.Contracts.Platform;

public interface INotificationService
{
	// 只给界面层自己发的通知用；应用层发 IAppNotification，文本由通知类型生成
	void Show(string title, string message, AppNotificationType type = AppNotificationType.Information, Uri? link = null);

	void Show(IAppNotification notification);
}
