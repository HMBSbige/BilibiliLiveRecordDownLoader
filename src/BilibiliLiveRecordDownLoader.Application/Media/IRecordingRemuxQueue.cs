namespace BilibiliLiveRecordDownLoader.Application.Media;

// 录完的文件要带上弹幕生成的章节，契约里的 RemuxInput 只给用户手动转封装用
internal interface IRecordingRemuxQueue
{
	// 外层任务在加入队列后完成，内层任务在转封装结束后给出最终状态
	Task<Task<BackgroundTaskSnapshot>> QueueRemuxAsync(string source, string destination, bool deleteSource, IReadOnlyList<RecordingChapter>? chapters);
}
