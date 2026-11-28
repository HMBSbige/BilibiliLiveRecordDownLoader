namespace BilibiliLiveRecordDownLoader.Application.Contracts.Tasks;

// FileName 是源文件名，和 Kind 一起组成标题；Speed 与 FFmpeg 输出的 speed 含义相同
public sealed record BackgroundTaskSnapshot
(
	Guid Id,
	BackgroundTaskKind Kind,
	string FileName,
	string? SourcePath,
	string? TargetPath,
	BackgroundTaskStatus Status,
	double? Progress,
	double? Speed,
	BackgroundTaskFailure? Failure
)
{
	public bool IsActive => Status is BackgroundTaskStatus.Queued or BackgroundTaskStatus.Running;
}
