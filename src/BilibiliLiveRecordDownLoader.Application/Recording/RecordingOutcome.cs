namespace BilibiliLiveRecordDownLoader.Application.Recording;

// 打不开流是录制时预期内的结果，和录到了数据一样返回，不当作异常
internal closed record RecordingOutcome
{
	public sealed record Recorded(RecordingAttempt Attempt) : RecordingOutcome;

	public sealed record NotOpened(OpenFailure Failure) : RecordingOutcome;
}

// Description 只写进日志；IsStreamerSilent 时多半是主播没在推流，不算线路故障
internal sealed record OpenFailure(string Description, RoomProblem Problem, bool IsStreamerSilent);
