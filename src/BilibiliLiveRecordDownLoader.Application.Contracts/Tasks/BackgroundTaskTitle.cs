using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Tasks;

// 任务列表显示的标题和任务失败的日志用同一个文本
public static class BackgroundTaskTitle
{
	public static string Format(BackgroundTaskKind kind, string fileName)
	{
		return kind switch
		{
			BackgroundTaskKind.Remux => AppLanguage.Current.TaskRemux.ToString(fileName),
			BackgroundTaskKind.RepairRemux => AppLanguage.Current.TaskRepairRemux.ToString(fileName),
			BackgroundTaskKind.Cut => AppLanguage.Current.TaskCut.ToString(fileName)
		};
	}
}
