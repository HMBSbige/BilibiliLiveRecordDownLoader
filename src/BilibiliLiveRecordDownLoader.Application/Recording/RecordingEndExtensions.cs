namespace BilibiliLiveRecordDownLoader.Application.Recording;

internal static class RecordingEndExtensions
{
	extension(RecordingEnd end)
	{
		public string Description => end switch
		{
			RecordingEnd.Completed { Reason: StreamEndReason.Discontinuity } => "the stream started a new timeline",
			RecordingEnd.Completed => "the stream ended",
			RecordingEnd.Idle idle => $"no data received for {idle.Timeout}",
			RecordingEnd.Faulted faulted => faulted.Exception.Message,
			RecordingEnd.WriteFailed writeFailed => writeFailed.Exception.Message
		};

		public EndpointFailure Failure => end switch
		{
			RecordingEnd.Completed { Reason: StreamEndReason.Discontinuity } => new EndpointFailure.StreamRestarted(),
			RecordingEnd.Completed => new EndpointFailure.StreamEnded(),
			RecordingEnd.Idle idle => new EndpointFailure.Idle(idle.Timeout),
			RecordingEnd.Faulted faulted => RecordingEnd.GetFailure(faulted.Exception),
			RecordingEnd.WriteFailed writeFailed => new EndpointFailure.WriteFailed(writeFailed.Exception.Failure)
		};

		public static EndpointFailure GetFailure(Exception exception)
		{
			return exception is TimeoutException ? new EndpointFailure.TimedOut() : new EndpointFailure.Other(exception.Message);
		}
	}
}
