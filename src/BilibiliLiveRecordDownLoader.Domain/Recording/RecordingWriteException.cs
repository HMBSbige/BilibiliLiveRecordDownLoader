namespace BilibiliLiveRecordDownLoader.Domain.Recording;

public sealed class RecordingWriteException(string message, string displayText, Exception innerException) : IOException(message, innerException)
{
	public RecordingWriteException(Exception innerException) : this($"Failed to write the recording: {innerException.Message}", innerException.Message, innerException)
	{
	}

	public string DisplayText { get; } = displayText;
}
