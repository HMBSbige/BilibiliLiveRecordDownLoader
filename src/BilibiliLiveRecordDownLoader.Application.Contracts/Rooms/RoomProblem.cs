namespace BilibiliLiveRecordDownLoader.Application.Contracts.Rooms;

// 房间录不上的原因；文本由界面按当前语言生成，切换语言后跟着变
public closed record RoomProblem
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
}
