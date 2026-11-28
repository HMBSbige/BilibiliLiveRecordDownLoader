namespace BilibiliLiveRecordDownLoader.Domain.Recording;

public sealed class RecordingWriteException(string message, RecordingWriteFailure failure, Exception innerException) : IOException(message, innerException)
{
	public RecordingWriteException(Exception innerException) : this($"Failed to write the recording: {innerException.Message}", new RecordingWriteFailure.SystemError(innerException.Message), innerException)
	{
	}

	public RecordingWriteFailure Failure { get; } = failure;
}
