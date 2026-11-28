using BilibiliLiveRecordDownLoader.Application.Media;
using System.Collections.Concurrent;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Fakes;

internal sealed record QueuedRemux(string Source, string Destination, bool DeleteSource, IReadOnlyList<RecordingChapter>? Chapters);

internal sealed class RecordingMediaTools : IRecordingRemuxQueue
{
	public ConcurrentQueue<QueuedRemux> Remuxes { get; } = new();

	// 键是转封装的目标路径
	public ConcurrentDictionary<string, IReadOnlyList<RecordingChapter>> Chapters { get; } = new();

	public Task<Task<BackgroundTaskSnapshot>> QueueRemuxAsync(string source, string destination, bool deleteSource, IReadOnlyList<RecordingChapter>? chapters)
	{
		if (chapters is not null)
		{
			Chapters[destination] = chapters;
		}

		Remuxes.Enqueue(new QueuedRemux(source, destination, deleteSource, chapters));
		return Task.FromResult(Task.FromResult(new BackgroundTaskSnapshot(Guid.NewGuid(), BackgroundTaskKind.Remux, Path.GetFileName(source), source, destination, BackgroundTaskStatus.Completed, 1, null, null)));
	}
}
