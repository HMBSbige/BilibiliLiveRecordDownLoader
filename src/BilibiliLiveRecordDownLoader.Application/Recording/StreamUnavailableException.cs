namespace BilibiliLiveRecordDownLoader.Application.Recording;

internal sealed class StreamUnavailableException(string message, RoomProblem problem, bool isStreamerSilent) : Exception(message)
{
	public RoomProblem Problem { get; } = problem;

	public bool IsStreamerSilent { get; } = isStreamerSilent;
}
