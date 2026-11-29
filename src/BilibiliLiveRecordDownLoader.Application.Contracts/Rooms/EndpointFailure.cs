using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Rooms;

public closed record EndpointFailure : ILocalizedFailure
{
	public sealed record StreamEnded : EndpointFailure;

	// HLS 换了新的时间线
	public sealed record StreamRestarted : EndpointFailure;

	// Timeout 内没有收到数据
	public sealed record Idle(TimeSpan Timeout) : EndpointFailure;

	public sealed record TimedOut : EndpointFailure;

	public sealed record WriteFailed(RecordingWriteFailure Failure) : EndpointFailure;

	public sealed record Other(string Message) : EndpointFailure;

	public string DisplayText => this switch
	{
		StreamEnded => AppLanguage.Current.RecordingStreamEnded,
		StreamRestarted => AppLanguage.Current.RecordingStreamRestarted,
		Idle idle => AppLanguage.Current.RecordingStreamIdle.ToString(idle.Timeout.TotalSeconds.ToString("0.#", AppLanguage.FormatCulture)),
		TimedOut => AppLanguage.Current.RecordingConnectionTimedOut,
		WriteFailed writeFailed => writeFailed.Failure.DisplayText,
		Other other => other.Message
	};
}
