namespace BilibiliLiveRecordDownLoader.Application.Contracts.Platform;

// 应用层发出的一次性通知；文本每次读取时按当前语言生成，通知服务在发出通知的那一刻读取
public interface IAppNotification
{
	// 不一定在界面线程上读取，数字要按 AppLanguage.FormatCulture 格式化
	string Title { get; }

	string Message { get; }

	AppNotificationType Type { get; }

	Uri? Link { get; }
}
