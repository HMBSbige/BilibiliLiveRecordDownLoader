namespace BilibiliLiveRecordDownLoader.Application.Danmaku;

internal closed class DanmakuSink(string path, IDanmakuWriter writer, DanmakuProfile profile)
{
	public string Path { get; } = path;

	public IDanmakuWriter Writer { get; } = writer;

	public DanmakuProfile Profile { get; } = profile;

	public string Title { get; set; } = string.Empty;

	public TimeSpan? GapStart { get; set; }

	public bool AwaitsConnection { get; set; }

	public TimeSpan LastTime { get; set; }

	public bool IsFailed { get; set; }

	public bool IsPaused { get; set; }

	public sealed class Video(string path, IDanmakuWriter writer, DanmakuProfile profile, DanmakuVideoRun run, string videoPath) : DanmakuSink(path, writer, profile)
	{
		public DanmakuVideoRun Run { get; } = run;

		public string VideoPath { get; } = videoPath;

		public List<DanmakuRecord> Ahead { get; } = [];

		public TimeSpan? GetDuration()
		{
			return Run.Timeline.GetDuration(VideoPath);
		}
	}

	public sealed class Text(string path, IDanmakuWriter writer, DanmakuProfile profile, long startTimestamp) : DanmakuSink(path, writer, profile)
	{
		public long StartTimestamp { get; } = startTimestamp;
	}
}

internal sealed class DanmakuVideoRun(IRecordingTimeline timeline, DanmakuRun run, DanmakuRunSettings settings)
{
	public IRecordingTimeline Timeline { get; } = timeline;

	public DanmakuRun Run { get; } = run;

	public DanmakuRunSettings Settings { get; set; } = settings;

	// 超出上一段末尾的记录，已经换算成下一段的时间
	public List<DanmakuRecord> Spill { get; } = [];

	public long LateCount { get; set; }

	public long NoNextFileCount { get; set; }
}

internal sealed class DanmakuTextRun(DanmakuRun run)
{
	public DanmakuRun Run { get; } = run;

	public DanmakuSink.Text? File { get; set; }
}
