namespace BilibiliLiveRecordDownLoader.ViewModels;

public interface ILoginPrompt
{
	Task ShowQrCodeLoginAsync(CancellationToken cancellationToken);
}
