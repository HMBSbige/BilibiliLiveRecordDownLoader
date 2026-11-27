namespace BilibiliLiveRecordDownLoader.Application.Tests.Fakes;

internal sealed class ControlledTimeline : IRecordingTimeline
{
	private readonly Queue<TaskCompletionSource<TimelinePosition?>> _results = new();
	private readonly Lock _lock = new();

	public TimelinePosition? Fallback { get; set; }

	public TaskCompletionSource Placing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

	public Func<string, TimeSpan?> Duration { get; init; } = static _ => TimeSpan.FromSeconds(30);

	public TaskCompletionSource<TimelinePosition?> Next()
	{
		TaskCompletionSource<TimelinePosition?> result = new(TaskCreationOptions.RunContinuationsAsynchronously);

		lock (_lock)
		{
			_results.Enqueue(result);
		}

		return result;
	}

	public async ValueTask<TimelinePosition?> PlaceAsync(long timestamp, CancellationToken cancellationToken)
	{
		TaskCompletionSource<TimelinePosition?>? result;
		Placing.TrySetResult();

		lock (_lock)
		{
			_results.TryDequeue(out result);
		}

		return result is null ? Fallback : await result.Task.WaitAsync(cancellationToken);
	}

	public VideoResolution? GetResolution(string path)
	{
		return new VideoResolution(1280, 720);
	}

	public TimeSpan? GetDuration(string path)
	{
		return Duration(path);
	}
}
