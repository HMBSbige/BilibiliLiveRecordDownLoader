using BilibiliLiveRecordDownLoader.Domain.Danmaku;

namespace BilibiliLiveRecordDownLoader.Domain.Recording;

public closed record PostProcessPlan
{
	public static PostProcessPlan Create(string path, long length, RecordingProfile recording, DanmakuProfile danmaku)
	{
		string stem = RecordingFileLayout.GetStem(path);

		if (!RecordingRetention.IsWorthKeeping(length))
		{
			return new Discard([stem + RecordingFileLayout.DanmakuExtension, stem + RecordingFileLayout.SubtitleExtension]);
		}

		// fMP4 总是原地转成普通 MP4，不需要 FFmpeg，转换和删除原文件的设置只管 FLV 和 TS
		bool isFmp4 = RecordingFileLayout.IsFmp4Recording(path);
		string? destination = isFmp4 || recording.ConvertToMp4 ? RecordingFileLayout.GetMp4ConversionPath(path) : null;

		RecordingConversion conversion = destination switch
		{
			null => new RecordingConversion.None(),
			{ } target when isFmp4 => new RecordingConversion.InPlace(target),
			{ } target => new RecordingConversion.Remux(target, recording.DeleteAfterConvert)
		};

		// 章节只能写进转换出的 MP4
		return new Keep(stem, danmaku.GenerateSubtitle ? stem + RecordingFileLayout.SubtitleExtension : null, danmaku.ShowPaidMessagesInSubtitle, danmaku.WriteChapters && destination is not null, conversion);
	}

	// 太短的录制：录制文件删掉之后才删 Companions，删不掉时弹幕和字幕还对得上留下的视频
	public sealed record Discard(IReadOnlyList<string> Companions) : PostProcessPlan;

	// SubtitlePath 为 null 表示不生成字幕
	public sealed record Keep(string Stem, string? SubtitlePath, bool ShowPaidMessagesInSubtitle, bool WriteChapters, RecordingConversion Conversion) : PostProcessPlan
	{
		public bool NeedsDanmaku => SubtitlePath is not null || WriteChapters;

		// 弹幕文件里没有直播标题时用录制文件名；Stem 已经去掉了扩展名
		public string GetLiveTitle(DanmakuFileSource source)
		{
			return source is DanmakuFileSource.Native { Header.Title: { Length: > 0 } title } ? title : Path.GetFileName(Stem);
		}
	}
}

public closed record RecordingConversion
{
	public sealed record None : RecordingConversion;

	// 不经过 FFmpeg，直接改写录制文件
	public sealed record InPlace(string Destination) : RecordingConversion;

	public sealed record Remux(string Destination, bool DeleteSource) : RecordingConversion;
}
