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

		public string DisplayText => end switch
		{
			RecordingEnd.Completed { Reason: StreamEndReason.Discontinuity } => AppLanguage.Current.RecordingStreamRestarted,
			RecordingEnd.Completed => AppLanguage.Current.RecordingStreamEnded,
			RecordingEnd.Idle idle => AppLanguage.Current.RecordingStreamIdle.ToString(idle.Timeout.TotalSeconds.ToString("0.#", CultureInfo.CurrentCulture)),
			RecordingEnd.Faulted faulted => RecordingEnd.GetDisplayText(faulted.Exception),
			RecordingEnd.WriteFailed writeFailed => writeFailed.Exception.DisplayText
		};

		public static string GetDisplayText(Exception exception)
		{
			return exception is TimeoutException ? AppLanguage.Current.RecordingConnectionTimedOut : exception.Message;
		}
	}
}
