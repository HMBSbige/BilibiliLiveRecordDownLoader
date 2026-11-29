using BilibiliLiveRecordDownLoader.Application.Contracts.Media;
using BilibiliLiveRecordDownLoader.Application.Media;
using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.Domain.Shared.Media;
using BilibiliLiveRecordDownLoader.Infrastructure.Media;
using BilibiliLiveRecordDownLoader.Infrastructure.Storage;
using MediaToolkit;
using System.Text;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Application;

[Timeout(TestTimeout)]
public sealed class MediaToolAppServiceTest
{
	private const int TestTimeout = 60_000;
	private const string FailureReason = "muxer does not support the codec";
	private const string OutputPathFile = "output-path.txt";
	private const string ArgumentsFile = "arguments.txt";

	// 负载高时启动假 FFmpeg 进程就要好几秒
	private static readonly TimeSpan ProcessWaitTimeout = TimeSpan.FromSeconds(30);

	private static readonly byte[] Sps = Convert.FromHexString("6764001FACD9");
	private static readonly byte[] AvcKeyFrame = FlvSamples.Tag(FlvSamples.VideoTag, 0, Convert.FromHexString("1701000000" + "00000005" + "6588840033"));
	private static readonly byte[] AacSequenceHeader = FlvSamples.Tag(FlvSamples.AudioTag, 0, Convert.FromHexString("AF00" + "1210"));
	private static readonly byte[] AacFrame = FlvSamples.Tag(FlvSamples.AudioTag, 23, Convert.FromHexString("AF01" + "21004990"));

	[Test]
	public async Task FailedRemuxDeletesPartialOutputAndKeepsSourceAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "in.flv", "source"u8.ToArray());
		string destination = directory.Combine("out.mkv");
		MediaToolAppService service = CreateService(directory, exitCode: 1);

		BackgroundTaskSnapshot snapshot = await (await service.EnqueueRemuxAsync(new RemuxInput(source, destination, true, new RemuxMode.Plain()), cancellationToken)).WaitAsync(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(snapshot.Status).IsEqualTo(BackgroundTaskStatus.Failed);
			await Assert.That(snapshot.Failure).IsEqualTo(new BackgroundTaskFailure.Media(new MediaFailure.FFmpegFailed(1, FailureReason)));
			await Assert.That(snapshot.Failure?.DisplayText).IsEqualTo(AppLanguage.Current.FFmpegFailed.ToString(1, FailureReason));
			await Assert.That(File.Exists(destination)).IsFalse();
			await Assert.That(File.Exists(source)).IsTrue();
		}
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task SuccessfulRemuxDeletesSourceOnlyWhenAskedAsync(bool deleteSource, CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "in.flv", "source"u8.ToArray());
		string destination = directory.Combine("out.mkv");
		MediaToolAppService service = CreateService(directory, exitCode: 0);

		BackgroundTaskSnapshot snapshot = await (await service.EnqueueRemuxAsync(new RemuxInput(source, destination, deleteSource, new RemuxMode.Plain()), cancellationToken)).WaitAsync(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(snapshot.Status).IsEqualTo(BackgroundTaskStatus.Completed);
			await Assert.That(File.Exists(destination)).IsTrue();
			await Assert.That(File.Exists(source)).IsEqualTo(!deleteSource);
		}
	}

	[Test]
	public async Task RepairIsOnlyAppliedToFlvSourcesAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "in.mp4", "not an flv file"u8.ToArray());
		string destination = directory.Combine("out.mkv");
		MediaToolAppService service = CreateService(directory, exitCode: 0);

		BackgroundTaskSnapshot snapshot = await (await service.EnqueueRemuxAsync(new RemuxInput(source, destination, false, new RemuxMode.RepairFlv()), cancellationToken)).WaitAsync(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That((snapshot.Kind, snapshot.FileName)).IsEqualTo((BackgroundTaskKind.Remux, "in.mp4"));
			await Assert.That(snapshot.Status).IsEqualTo(BackgroundTaskStatus.Completed);
			await Assert.That(File.Exists(destination)).IsTrue();
		}
	}

	[Test]
	[MethodDataSource(nameof(UnrepairableFlvs))]
	public async Task UnrepairableFlvFailsAndKeepsSourceAsync(byte[] flv, Func<string, string> expectedMessage, CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "live.flv", flv);
		string destination = directory.Combine("out.mp4");
		MediaToolAppService service = CreateService(directory, exitCode: 0);

		BackgroundTaskSnapshot snapshot = await (await service.EnqueueRemuxAsync(new RemuxInput(source, destination, true, new RemuxMode.RepairFlv()), cancellationToken)).WaitAsync(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(snapshot.Status).IsEqualTo(BackgroundTaskStatus.Failed);
			await Assert.That(snapshot.Failure).IsTypeOf<BackgroundTaskFailure.Media>();
			await Assert.That(snapshot.Failure?.DisplayText).IsEqualTo(expectedMessage("live.flv"));
			await Assert.That(File.Exists(source)).IsTrue();
			await Assert.That(File.Exists(destination)).IsFalse();
			await Assert.That(Directory.EnumerateDirectories(directory.Root)).IsEmpty();
		}
	}

	public static IEnumerable<Func<(byte[] Flv, Func<string, string> ExpectedMessage)>> UnrepairableFlvs()
	{
		yield return static () => ([.. FlvSamples.Header, .. FlvSamples.HevcSequenceHeader(Sps, false), .. FlvSamples.Video(VideoStyle.LegacyHevc, VideoPacket.KeyFrame, 0), .. AacSequenceHeader, .. AacFrame], UnsupportedCodec);
		yield return static () => ([.. FlvSamples.Header, .. FlvSamples.AvcSequenceHeader(Sps), .. AvcKeyFrame, .. FlvSamples.Tag(FlvSamples.AudioTag, 0, Convert.FromHexString("2F01" + "21004990"))], UnsupportedCodec);
		yield return static () => (FlvSamples.Header, static name => AppLanguage.Current.FlvNoSupportedTracks.ToString(name));
		yield return static () => ("not an flv file"u8.ToArray(), static name => AppLanguage.Current.NotFlvFile.ToString(name));

		static string UnsupportedCodec(string name)
		{
			return AppLanguage.Current.FlvRepairUnsupportedCodec.ToString(name);
		}
	}

	[Test]
	[Arguments(-1, 1000)]
	[Arguments(1000, 1000)]
	public async Task CutRejectsInvalidTimeRangeAsync(int startMilliseconds, int endMilliseconds, CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		MediaToolAppService service = CreateServiceWithoutFFmpeg(CreateTasks());
		CutInput input = new(directory.Combine("in.mp4"), directory.Combine("out.mp4"), TimeSpan.FromMilliseconds(startMilliseconds), TimeSpan.FromMilliseconds(endMilliseconds));

		UserFriendlyException? exception = await Assert.That(() => service.QueueCutAsync(input, cancellationToken)).ThrowsExactly<UserFriendlyException>().WithMessage(AppLanguage.Current.InvalidTimeRange);

		await Assert.That(exception?.Failure).IsEqualTo(new MediaToolFailure.InvalidTimeRange());
	}

	[Test]
	public async Task MissingSourceIsReportedToTheUserAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = directory.Combine("missing.flv");
		MediaToolAppService service = CreateService(directory, exitCode: 0);

		UserFriendlyException? exception = await Assert.That(() => service.QueueRemuxAsync(new RemuxInput(source, directory.Combine("out.mp4"), false, new RemuxMode.Plain()), cancellationToken)).ThrowsExactly<UserFriendlyException>().WithMessage(AppLanguage.Current.FileNotFound.ToString(source));

		await Assert.That(exception?.Failure).IsEqualTo(new MediaToolFailure.SourceNotFound(source));
	}

	[Test]
	public async Task MissingFFmpegIsReportedWithItsOwnExceptionAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "in.flv", "source"u8.ToArray());
		AppConfig config = AppConfig.CreateDefault() with { FFmpegPath = directory.Combine(Path.Combine("missing", "ffmpeg")) };
		MediaToolAppService service = new(new FFmpegMediaProcessor(new FakeConfigManager(config), NullLogger<FFmpegMediaProcessor>.Instance), new RecordingFileSystem(), CreateTasks(), NullLogger<MediaToolAppService>.Instance);

		await Assert.That(() => service.QueueRemuxAsync(new RemuxInput(source, directory.Combine("out.mp4"), false, new RemuxMode.Plain()), cancellationToken)).ThrowsExactly<FFmpegNotFoundException>().WithMessage(AppLanguage.Current.FFmpegNotFound);
	}

	[Test]
	public async Task SameSourceAndDestinationIsReportedToTheUserAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "in.flv", "source"u8.ToArray());
		MediaToolAppService service = CreateService(directory, exitCode: 0);
		CutInput input = new(source, source, TimeSpan.Zero, TimeSpan.FromSeconds(1));

		UserFriendlyException? exception = await Assert.That(() => service.QueueCutAsync(input, cancellationToken)).ThrowsExactly<UserFriendlyException>().WithMessage(AppLanguage.Current.SameInputAndOutput);

		await Assert.That(exception?.Failure).IsEqualTo(new MediaToolFailure.SameInputAndOutput());
	}

	[Test]
	public async Task InvalidDestinationIsReportedToTheUserWithTheSystemMessageAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "in.flv", "source"u8.ToArray());
		string destination = directory.Combine("out") + "\0.mp4";
		string expected = Assert.Throws<ArgumentException>(() => Path.GetFullPath(destination)).Message;
		MediaToolAppService service = CreateService(directory, exitCode: 0);

		UserFriendlyException? exception = await Assert.That(() => service.QueueRemuxAsync(new RemuxInput(source, destination, false, new RemuxMode.Plain()), cancellationToken)).ThrowsExactly<UserFriendlyException>().WithMessage(expected);

		await Assert.That(exception?.Failure).IsEqualTo(new MediaToolFailure.InvalidPath(expected));
	}

	[Test]
	public async Task DestinationDoesNotExistWhileFFmpegIsWritingAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "in.flv", "source"u8.ToArray());
		string destination = directory.Combine("out.mp4");
		BackgroundTaskAppService tasks = CreateTasks();
		MediaToolAppService service = CreateService(directory, exitCode: 0, tasks, waitsForQuit: true);

		Task<BackgroundTaskSnapshot> completion = await service.EnqueueRemuxAsync(new RemuxInput(source, destination, true, new RemuxMode.Plain()), cancellationToken);
		string output = await WaitForOutputPathAsync(directory, cancellationToken);
		bool destinationExistedWhileWriting = File.Exists(destination);
		bool outputExistedWhileWriting = File.Exists(output);
		bool stemAvailableWhileWriting = RecordingFileLayout.IsStemAvailable(RecordingFileLayout.GetStem(destination), File.Exists);
		FileAttributes workDirectoryAttributes = File.GetAttributes(Path.GetDirectoryName(output) ?? string.Empty);

		tasks.Cancel(tasks.GetTasks().Single().Id);
		BackgroundTaskSnapshot snapshot = await completion.WaitAsync(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(destinationExistedWhileWriting).IsFalse();
			await Assert.That(outputExistedWhileWriting).IsTrue();
			await Assert.That(stemAvailableWhileWriting).IsTrue();
			await Assert.That(Path.GetFileName(output)).IsEqualTo("out.mp4");
			await Assert.That(Path.GetDirectoryName(Path.GetDirectoryName(output))).IsEqualTo(directory.Root);
			await Assert.That(Path.GetFileName(Path.GetDirectoryName(output))).StartsWith(".");
			await Assert.That(workDirectoryAttributes).HasFlag(FileAttributes.Hidden);
			await Assert.That(snapshot.Status).IsEqualTo(BackgroundTaskStatus.Canceled);
			await Assert.That(File.Exists(destination)).IsFalse();
			await Assert.That(File.Exists(source)).IsTrue();
			await Assert.That(Directory.EnumerateDirectories(directory.Root)).IsEmpty();
		}
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task SuccessMovesTheOutputOntoTheDestinationAsync(bool destinationExists, CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "in.flv", "source"u8.ToArray());
		string destination = directory.Combine("out.mp4");

		if (destinationExists)
		{
			WriteFile(directory, "out.mp4", "old"u8.ToArray());
		}

		MediaToolAppService service = CreateService(directory, exitCode: 0);

		BackgroundTaskSnapshot snapshot = await (await service.EnqueueRemuxAsync(new RemuxInput(source, destination, false, new RemuxMode.Plain()), cancellationToken)).WaitAsync(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(snapshot.Status).IsEqualTo(BackgroundTaskStatus.Completed);
			await Assert.That(await ReadOutputPathAsync(directory, cancellationToken)).IsNotEqualTo(destination);
			await Assert.That((await File.ReadAllTextAsync(destination, cancellationToken)).Trim()).IsEqualTo("partial");
			await Assert.That(Directory.EnumerateDirectories(directory.Root)).IsEmpty();
		}
	}

	[Test]
	public async Task RemuxDeletesOnlyStaleWorkDirectoriesAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "in.flv", "source"u8.ToArray());
		string destination = directory.Combine("out.mp4");
		string stale = CreateDirectory(directory, ".remux-stale", TimeSpan.FromDays(2));
		string running = CreateDirectory(directory, ".remux-running", TimeSpan.FromHours(1));
		string unrelated = CreateDirectory(directory, ".unrelated", TimeSpan.FromDays(2));
		MediaToolAppService service = CreateService(directory, exitCode: 0);

		BackgroundTaskSnapshot snapshot = await (await service.EnqueueRemuxAsync(new RemuxInput(source, destination, false, new RemuxMode.Plain()), cancellationToken)).WaitAsync(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(snapshot.Status).IsEqualTo(BackgroundTaskStatus.Completed);
			await Assert.That(Directory.Exists(stale)).IsFalse();
			await Assert.That(Directory.Exists(running)).IsTrue();
			await Assert.That(Directory.Exists(unrelated)).IsTrue();
		}

		static string CreateDirectory(TestDirectory directory, string name, TimeSpan age)
		{
			string path = directory.Combine(name);
			Directory.CreateDirectory(path);
			File.WriteAllText(Path.Combine(path, "partial.mp4"), "partial");
			Directory.SetLastWriteTimeUtc(path, DateTime.UtcNow - age);
			return path;
		}
	}

	[Test]
	public async Task FailureLeavesAnExistingDestinationUntouchedAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "in.flv", "source"u8.ToArray());
		string destination = WriteFile(directory, "out.mp4", "old"u8.ToArray());
		MediaToolAppService service = CreateService(directory, exitCode: 1);

		BackgroundTaskSnapshot snapshot = await (await service.EnqueueRemuxAsync(new RemuxInput(source, destination, true, new RemuxMode.Plain()), cancellationToken)).WaitAsync(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(snapshot.Status).IsEqualTo(BackgroundTaskStatus.Failed);
			await Assert.That(await File.ReadAllTextAsync(destination, cancellationToken)).IsEqualTo("old");
			await Assert.That(File.Exists(source)).IsTrue();
			await Assert.That(Directory.EnumerateDirectories(directory.Root)).IsEmpty();
		}
	}

	[Test]
	public async Task CutWritesBesideTheDestinationFirstAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "in.mp4", "source"u8.ToArray());
		string destination = directory.Combine("cut.mp4");
		BackgroundTaskAppService tasks = CreateTasks();
		MediaToolAppService service = CreateService(directory, exitCode: 0, tasks);

		await service.QueueCutAsync(new CutInput(source, destination, TimeSpan.Zero, TimeSpan.FromSeconds(1)), cancellationToken);
		await TestWait.UntilAsync(() => !tasks.HasActiveTasks, "the cut task finishes", cancellationToken, ProcessWaitTimeout);
		BackgroundTaskSnapshot cut = await Assert.That(tasks.GetTasks()).HasSingleItem();

		using (Assert.Multiple())
		{
			await Assert.That(cut.Status).IsEqualTo(BackgroundTaskStatus.Completed);
			await Assert.That((cut.Kind, cut.FileName)).IsEqualTo((BackgroundTaskKind.Cut, "in.mp4"));
			await Assert.That(await ReadOutputPathAsync(directory, cancellationToken)).IsNotEqualTo(destination);
			await Assert.That(File.Exists(destination)).IsTrue();
			await Assert.That(Directory.EnumerateDirectories(directory.Root)).IsEmpty();
		}
	}

	[Test]
	public async Task RepairWritesBesideTheDestinationFirstAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "live.flv", [.. FlvSamples.Header, .. FlvSamples.AvcSequenceHeader(Sps), .. AvcKeyFrame, .. AacSequenceHeader, .. AacFrame]);
		string destination = directory.Combine("out.mp4");
		MediaToolAppService service = CreateService(directory, exitCode: 0);

		BackgroundTaskSnapshot snapshot = await (await service.EnqueueRemuxAsync(new RemuxInput(source, destination, false, new RemuxMode.RepairFlv()), cancellationToken)).WaitAsync(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(snapshot.Status).IsEqualTo(BackgroundTaskStatus.Completed);
			await Assert.That((snapshot.Kind, snapshot.FileName)).IsEqualTo((BackgroundTaskKind.RepairRemux, "live.flv"));
			await Assert.That(await ReadOutputPathAsync(directory, cancellationToken)).IsNotEqualTo(destination);
			await Assert.That(File.Exists(destination)).IsTrue();
			await Assert.That(Directory.EnumerateDirectories(directory.Root)).IsEmpty();
		}
	}

	[Test]
	public async Task RecordingChaptersGoIntoTheRemuxThroughATemporaryFileAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "in.flv", "source"u8.ToArray());
		string destination = directory.Combine("out.mp4");
		string? chaptersFile = null;
		IReadOnlyList<MediaChapter>? written = null;
		MediaToolAppService service = CreateService(directory, exitCode: 0, writeChaptersFile: (file, chapters, ct) =>
		{
			chaptersFile = file;
			written = chapters;
			return FFmpegMetadata.WriteChaptersFileAsync(file, chapters, ct);
		});

		BackgroundTaskSnapshot snapshot = await (await service.QueueRemuxAsync(source, destination, false, [new RecordingChapter(TimeSpan.Zero, TimeSpan.FromSeconds(100), "测试标题")])).WaitAsync(cancellationToken);

		string file = await Assert.That(chaptersFile).IsNotNull();

		using (Assert.Multiple())
		{
			await Assert.That(snapshot.Status).IsEqualTo(BackgroundTaskStatus.Completed);
			await Assert.That((snapshot.Kind, snapshot.FileName)).IsEqualTo((BackgroundTaskKind.Remux, "in.flv"));
			await Assert.That(written).IsEquivalentTo([new MediaChapter(TimeSpan.Zero, TimeSpan.FromSeconds(100), "测试标题")]);
			await Assert.That(await ReadArgumentsAsync(directory, cancellationToken)).Contains("-map_chapters").And.Contains(file);
			await Assert.That(File.Exists(file)).IsFalse();
			await Assert.That(File.Exists(destination)).IsTrue();
		}
	}

	[Test]
	public async Task ChaptersThatCannotBeWrittenAreLeftOutOfTheConversionAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = WriteFile(directory, "in.flv", "source"u8.ToArray());
		string destination = directory.Combine("out.mp4");
		string? chaptersFile = null;
		MediaToolAppService service = CreateService(directory, exitCode: 0, writeChaptersFile: async (file, _, ct) =>
		{
			chaptersFile = file;
			await File.WriteAllTextAsync(file, ";FFMETADATA1\n", ct);
			throw new IOException("disk full");
		});

		BackgroundTaskSnapshot snapshot = await (await service.QueueRemuxAsync(source, destination, false, [new RecordingChapter(TimeSpan.Zero, TimeSpan.FromSeconds(60), "title")])).WaitAsync(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(snapshot.Status).IsEqualTo(BackgroundTaskStatus.Completed);
			await Assert.That(await ReadArgumentsAsync(directory, cancellationToken)).DoesNotContain("-map_chapters");
			await Assert.That(chaptersFile).IsNotNull();
			await Assert.That(File.Exists(chaptersFile)).IsFalse();
			await Assert.That(File.Exists(destination)).IsTrue();
		}
	}

	[Test]
	[Arguments("a.TS", "a.mp4")]
	[Arguments("20260102_030405_fmp4.mp4", "20260102_030405.mp4")]
	[Arguments("a.mp4", null)]
	public async Task RemuxDestinationFollowsTheRecordingConversionRuleAsync(string fileName, string? expected, CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string source = directory.Combine(fileName);
		await File.WriteAllTextAsync(source, "source", cancellationToken);
		MediaToolAppService service = CreateServiceWithoutFFmpeg(CreateTasks());

		string? suggested = service.SuggestRemuxDestination(source);

		await Assert.That(suggested).IsEqualTo(expected is null ? null : directory.Combine(expected));
	}

	[Test]
	public async Task SuggestedDestinationsSkipExistingFilesAndOutputsOfActiveTasksAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await File.WriteAllTextAsync(directory.Combine("a.mp4"), "user", cancellationToken);
		await File.WriteAllTextAsync(directory.Combine("a_1.flv"), "user", cancellationToken);
		BackgroundTaskAppService tasks = CreateTasks();
		_ = tasks.Enqueue(BackgroundTaskKind.Remux, "running", "active", static (_, token) => Task.Delay(Timeout.InfiniteTimeSpan, token), targetPath: directory.Combine("a_1.mp4"));
		_ = tasks.Enqueue(BackgroundTaskKind.Remux, "queued", "active", static (_, _) => Task.CompletedTask, targetPath: directory.Combine("a_2.flv"));
		await tasks.Enqueue(BackgroundTaskKind.Remux, "failed", "finished", static (_, _) => Task.FromException(new InvalidOperationException()), targetPath: directory.Combine("a_2.mp4"));
		MediaToolAppService service = CreateServiceWithoutFFmpeg(tasks);

		try
		{
			(string? remux, string? cut) = (service.SuggestRemuxDestination(directory.Combine("a.flv")), service.SuggestCutDestination(directory.Combine("a.flv")));

			await Assert.That((remux, cut)).IsEqualTo((directory.Combine("a_2.mp4"), directory.Combine("a_3.flv")));
		}
		finally
		{
			await tasks.StopAsync();
		}
	}

	private static MediaToolAppService CreateService(TestDirectory directory, int exitCode, BackgroundTaskAppService? tasks = null, bool waitsForQuit = false, Func<string, IReadOnlyList<MediaChapter>, CancellationToken, Task>? writeChaptersFile = null)
	{
		AppConfig config = AppConfig.CreateDefault() with { FFmpegPath = CreateFakeFFmpeg(directory, exitCode, waitsForQuit) };
		FFmpegMediaProcessor processor = new(new FakeConfigManager(config), NullLogger<FFmpegMediaProcessor>.Instance)
		{
			WriteChaptersFile = writeChaptersFile ?? FFmpegMetadata.WriteChaptersFileAsync
		};
		return new MediaToolAppService(processor, new RecordingFileSystem(), tasks ?? CreateTasks(), NullLogger<MediaToolAppService>.Instance);
	}

	private static MediaToolAppService CreateServiceWithoutFFmpeg(BackgroundTaskAppService tasks)
	{
		return new MediaToolAppService(new FFmpegMediaProcessor(new FakeConfigManager(), NullLogger<FFmpegMediaProcessor>.Instance), new RecordingFileSystem(), tasks, NullLogger<MediaToolAppService>.Instance);
	}

	private static BackgroundTaskAppService CreateTasks()
	{
		return new BackgroundTaskAppService(TimeProvider.System, NullLogger<BackgroundTaskAppService>.Instance);
	}

	private static string CreateFakeFFmpeg(TestDirectory directory, int exitCode, bool waitsForQuit)
	{
		if (OperatingSystem.IsWindows())
		{
			// set /p 读到管道里已有的字节就返回，不等换行
			string wait = waitsForQuit ? "set /p quit=\r\n" : string.Empty;
			return WriteFile(directory, "ffmpeg.cmd", Encoding.ASCII.GetBytes($"@echo off\r\nfor %%a in (%*) do set \"last=%%~a\"\r\n>\"%last%\" echo partial\r\n>\"%~dp0{OutputPathFile}\" echo %last%\r\n>\"%~dp0{ArgumentsFile}\" echo %*\r\n>&2 echo {FailureReason}\r\n{wait}exit /b {exitCode}\r\n"));
		}

		string readQuit = waitsForQuit ? "head -c 1 >/dev/null\n" : string.Empty;
		string path = WriteFile(directory, "ffmpeg", Encoding.ASCII.GetBytes($"#!/bin/sh\nfor last; do :; done\necho partial > \"$last\"\necho \"$last\" > \"$(dirname \"$0\")/{OutputPathFile}\"\necho \"$@\" > \"$(dirname \"$0\")/{ArgumentsFile}\"\necho '{FailureReason}' >&2\n{readQuit}exit {exitCode}\n"));
		File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
		return path;
	}

	private static async Task<string> ReadOutputPathAsync(TestDirectory directory, CancellationToken cancellationToken)
	{
		return (await File.ReadAllTextAsync(directory.Combine(OutputPathFile), cancellationToken)).Trim();
	}

	private static Task<string> ReadArgumentsAsync(TestDirectory directory, CancellationToken cancellationToken)
	{
		return File.ReadAllTextAsync(directory.Combine(ArgumentsFile), cancellationToken);
	}

	private static async Task<string> WaitForOutputPathAsync(TestDirectory directory, CancellationToken cancellationToken)
	{
		// 路径文件可能还没写完
		await TestWait.UntilAsync(() => File.Exists(directory.Combine(OutputPathFile)) && new FileInfo(directory.Combine(OutputPathFile)).Length > 0, "the fake FFmpeg writes its output path", cancellationToken, ProcessWaitTimeout);
		return await ReadOutputPathAsync(directory, cancellationToken);
	}

	private static string WriteFile(TestDirectory directory, string name, byte[] content)
	{
		string path = directory.Combine(name);
		File.WriteAllBytes(path, content);
		return path;
	}
}
