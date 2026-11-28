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

	// 仅弹幕文件头里的偏移是 0，不用配置的偏移
	public TimeSpan FromFileTime(TimeSpan time)
	{
		return this switch
		{
			Video video => DanmakuSegmentTiming.FromFileTime(time, video.Profile.Offset),
			Text => time
		};
	}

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

	// 按段开始的先后登记，没录弹幕的段值为 null
	public OrderedDictionary<string, DanmakuSink.Video?> Sinks { get; } = new(StringComparer.Ordinal);

	// 超出上一段末尾的记录，已经换算成下一段的时间
	public List<DanmakuRecord> Spill { get; } = [];

	public long LateCount { get; set; }

	public long NoNextFileCount { get; set; }

	// 还没登记的是最新的一段
	public bool HasOpenSinkBefore(DanmakuSink.Video sink)
	{
		foreach (DanmakuSink.Video? other in Sinks.Values)
		{
			if (ReferenceEquals(other, sink))
			{
				return false;
			}

			if (other is not null)
			{
				return true;
			}
		}

		return false;
	}
}

internal sealed class DanmakuTextRun(DanmakuRun run)
{
	public DanmakuRun Run { get; } = run;

	public DanmakuSink.Text? File { get; set; }
}
