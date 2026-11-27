namespace BilibiliLiveRecordDownLoader.Application.Contracts.Media;

public closed record RemuxMode
{
	public sealed record Plain : RemuxMode;

	public sealed record RepairFlv : RemuxMode;
}
