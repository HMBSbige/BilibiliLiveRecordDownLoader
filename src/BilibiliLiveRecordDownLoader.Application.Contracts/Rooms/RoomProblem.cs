using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Rooms;

public closed record RoomProblem : ILocalizedFailure
{
	// 这路流的这个主机打不开，或者连上之后很快就断了
	public sealed record EndpointFailed(StreamCandidateDto Stream, string Host, EndpointFailure Failure) : RoomProblem;

	public sealed record NoStreamOffered : RoomProblem;

	public sealed record NoStreamLeft : RoomProblem;

	public sealed record StreamsUnavailable(EndpointFailed Last) : RoomProblem;

	public sealed record WriteFailed(RecordingWriteFailure Failure) : RoomProblem;

	// 请求被哔哩哔哩拦截
	public sealed record RateLimited : RoomProblem;

	public sealed record RequestTimedOut : RoomProblem;

	// Message 是异常消息原文，抛出时就定下了语言
	public sealed record Other(string Message) : RoomProblem;

	public string DisplayText => this switch
	{
		EndpointFailed failed => AppLanguage.Current.RecordingEndpointFailed.ToString(Describe(failed.Stream), failed.Host, failed.Failure.DisplayText),
		NoStreamOffered => AppLanguage.Current.RecordingNoStreamOffered,
		NoStreamLeft => AppLanguage.Current.RecordingNoStreamLeft,
		StreamsUnavailable unavailable => AppLanguage.Current.RecordingStreamsUnavailable.ToString(unavailable.Last.DisplayText),
		WriteFailed writeFailed => writeFailed.Failure.DisplayText,
		RateLimited => AppLanguage.Current.RequestRateLimited,
		RequestTimedOut => AppLanguage.Current.RequestTimedOut,
		Other other => other.Message
	};

	private static string Describe(StreamCandidateDto stream)
	{
		return stream switch
		{
			StreamCandidateDto.Listed listed => $"{listed.Format}/{listed.Codec}",
			StreamCandidateDto.Variant variant => AppLanguage.Current.RecordingVariantStream.ToString(variant.Format, variant.Codec, variant.Quality.GetDisplayName(variant.QualityName))
		};
	}
}
