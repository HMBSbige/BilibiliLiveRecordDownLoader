namespace BilibiliLiveRecordDownLoader.Application.Rooms;

// 录制循环读写的房间状态；每个成员各自进出房间的锁，循环不在锁内调用它们
// 录制器的进度也报给房间，所以它同时是录制器的观察者
internal interface IRecordingLoopHost : IRecordingObserver
{
	long RoomId { get; }

	RoomConfig Settings { get; }

	string? Title { get; }

	string StreamerName { get; }

	bool ShouldKeepRecording(CancellationToken cancellationToken);

	// 接口访问不到时返回 false；取消时抛出，应答已经收到也一样
	Task<bool> TryRefreshAsync(CancellationToken cancellationToken);

	void SetConnecting();

	void SetLastError(RoomProblem? error);

	void SetSplitControl(SplitControl split);

	// 取走还没交给后处理的那一段
	(string Path, Task Closed)? TakeRecording();

	ValueTask<SegmentContext> GetSegmentContextAsync();

	// 循环退出后调用，这时可能又要开始下一个循环
	void OnRecordingLoopEnded();
}
