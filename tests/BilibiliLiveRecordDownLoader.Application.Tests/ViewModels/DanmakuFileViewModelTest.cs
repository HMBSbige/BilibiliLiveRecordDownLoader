using BilibiliLiveRecordDownLoader.Application.Contracts.Danmaku;
using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.Domain.Shared.Media;
using BilibiliLiveRecordDownLoader.ViewModels.Danmaku;
using ReactiveUI.Primitives;
using System.Globalization;
using System.Windows.Input;

namespace BilibiliLiveRecordDownLoader.Application.Tests.ViewModels;

public sealed class DanmakuFileViewModelTest
{
	private const string DanmakuPath = "room/20261122-200000_标题_001.xml";

	private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

	private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");

	private static readonly DanmakuHighlightDto Highlight = new(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(70), TimeSpan.FromSeconds(80), "好耶");

	internal static DanmakuFileDto CreateFile(TimeSpan offset = default, string? video = "room/20261122-200000_标题_001.flv", bool isNative = true, params double[] seconds)
	{
		DanmakuFileSourceDto source = isNative
			? new DanmakuFileSourceDto.Native("主播", "标题", offset)
			: new DanmakuFileSourceDto.Standard();
		DanmakuFileEntryDto[] entries = [.. seconds.Select(static second => new DanmakuFileEntryDto(TimeSpan.FromSeconds(second), FakeDanmakuFeed.Comment(second.ToString(CultureInfo.InvariantCulture))))];

		return new DanmakuFileDto(DanmakuPath, source, entries, true, new DanmakuDensityDto(TimeSpan.FromSeconds(5), [1, 2, 3]), [Highlight], video);
	}

	[Test]
	[Arguments(25d, "30")]
	[Arguments(30d, "30")]
	[Arguments(500d, "90")]
	public async Task JumpingSelectsTheFirstEntryNotBeforeTheTimeAsync(double seconds, string expected)
	{
		using DanmakuFileViewModel viewModel = new(CreateFile(seconds: [10, 20, 30, 90]), new FakeDanmakuAppService());

		((ICommand)viewModel.JumpToCommand).Execute(TimeSpan.FromSeconds(seconds));

		await Assert.That(viewModel.SelectedEntry?.Text).IsEqualTo(expected);
	}

	[Test]
	public async Task JumpingSkipsFilteredEntriesAsync()
	{
		DanmakuFileDto file = CreateFile(seconds: [10, 30]) with
		{
			Entries =
			[
				new DanmakuFileEntryDto(TimeSpan.FromSeconds(10), FakeDanmakuFeed.Comment("a")),
				new DanmakuFileEntryDto(TimeSpan.FromSeconds(20), new DanmakuEntryDto.Gift(new DanmakuSenderDto(1, "x", GuardLevel.None, null), "小花花", 1, 100)),
				new DanmakuFileEntryDto(TimeSpan.FromSeconds(30), FakeDanmakuFeed.Comment("b"))
			]
		};
		using DanmakuFileViewModel viewModel = new(file, new FakeDanmakuAppService());

		viewModel.Filter.ShowGifts = false;
		((ICommand)viewModel.JumpToCommand).Execute(TimeSpan.FromSeconds(15));

		await Assert.That(viewModel.SelectedEntry?.Text).IsEqualTo("b");
	}

	[Test]
	public async Task OnlyNativeFilesCanBeRewrittenAsync()
	{
		using DanmakuFileViewModel native = new(CreateFile(TimeSpan.FromSeconds(1.5), seconds: [1]), new FakeDanmakuAppService());
		using DanmakuFileViewModel standard = new(CreateFile(isNative: false, seconds: [1]), new FakeDanmakuAppService());

		using (Assert.Multiple())
		{
			await Assert.That((native.CanAdjustOffset, native.OffsetSeconds, native.Notice)).IsEqualTo((true, 1.5m, null));
			await Assert.That((standard.CanAdjustOffset, standard.Notice)).IsEqualTo((false, AppLanguage.Current.DanmakuFileReadOnly));
			await Assert.That(((ICommand)standard.RegenerateCommand).CanExecute(null)).IsFalse();
		}
	}

	public static IEnumerable<Func<(DanmakuOffsetResult Result, string Message, AppNotificationType Type)>> RewriteResults()
	{
		yield return static () => (new DanmakuOffsetResult.Updated(null), AppLanguage.Current.DanmakuOffsetSaved, AppNotificationType.Success);
		yield return static () => (new DanmakuOffsetResult.Updated("room/20261122-200000_标题_001.ass"), AppLanguage.Current.DanmakuSubtitleRegenerated, AppNotificationType.Success);
		yield return static () => (new DanmakuOffsetResult.SubtitleNotWritten("room/a.ass", "locked"), AppLanguage.Current.DanmakuSubtitleNotWritten.ToString("a.ass", "locked"), AppNotificationType.Warning);
	}

	// 53.669 经 double 换算会略小于真值，按毫秒截断写进文件头后少 1 毫秒
	[Test]
	[MethodDataSource(nameof(RewriteResults))]
	public async Task RegeneratingReloadsTheFileWithTheNewOffsetAsync(DanmakuOffsetResult result, string message, AppNotificationType type, CancellationToken cancellationToken)
	{
		FakeDanmakuAppService danmaku = new();
		TimeSpan? requested = null;
		danmaku.ChangeOffset = (_, offset) =>
		{
			requested = offset;
			return result;
		};
		danmaku.OpenFile = static (_, _) => Task.FromResult(CreateFile(TimeSpan.FromSeconds(2), seconds: [12, 22]));
		using DanmakuFileViewModel viewModel = new(CreateFile(seconds: [10, 20]), danmaku);

		viewModel.OffsetSeconds = 53.669m;
		((ICommand)viewModel.RegenerateCommand).Execute(null);
		await WaitForMessageAsync(viewModel, cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(requested).IsEqualTo(TimeSpan.FromMilliseconds(53_669));
			await Assert.That(viewModel.Entries.Select(static entry => entry.Text)).IsEquivalentTo(["12", "22"], CollectionOrdering.Matching);
			await Assert.That((viewModel.Message, viewModel.MessageType)).IsEqualTo((message, type));
		}
	}

	public static IEnumerable<Func<(Exception Failure, string Message)>> RewriteFailures()
	{
		yield return static () => (new UserFriendlyException(new DanmakuFailure.NotRewritable()), AppLanguage.Current.DanmakuFileNotRewritable);
		yield return static () => (new UserFriendlyException(new DanmakuFailure.FileInUse(DanmakuPath)), AppLanguage.Current.DanmakuFileInUse.ToString(DanmakuPath));
		yield return static () => (new UserFriendlyException(new DanmakuFailure.FileNotFound(DanmakuPath)), AppLanguage.Current.FileNotFound.ToString(DanmakuPath));
	}

	[Test]
	[MethodDataSource(nameof(RewriteFailures))]
	public async Task RewriteFailuresAreShownWithTheirReasonAsync(Exception failure, string message, CancellationToken cancellationToken)
	{
		FakeDanmakuAppService danmaku = new() { ChangeOffset = (_, _) => throw failure };
		using DanmakuFileViewModel viewModel = new(CreateFile(seconds: [1]), danmaku);

		((ICommand)viewModel.RegenerateCommand).Execute(null);
		await WaitForMessageAsync(viewModel, cancellationToken);

		await Assert.That((viewModel.Message, viewModel.MessageType)).IsEqualTo((message, AppNotificationType.Error));
	}

	// 语言是进程级的；期望文本要在切换之后再取
	[Test]
	[NotInParallel]
	public async Task RewriteFailureFollowsALanguageSwitchAsync(CancellationToken cancellationToken)
	{
		using AppLanguageScope language = new(English, English);
		FakeDanmakuAppService danmaku = new() { ChangeOffset = static (_, _) => throw new UserFriendlyException(new DanmakuFailure.FileInUse(DanmakuPath)) };
		using DanmakuFileViewModel viewModel = new(CreateFile(seconds: [1]), danmaku);
		((ICommand)viewModel.RegenerateCommand).Execute(null);
		await WaitForMessageAsync(viewModel, cancellationToken);
		string? before = viewModel.Message;
		string expectedBefore = AppLanguage.Current.DanmakuFileInUse.ToString(DanmakuPath);

		AppLanguage.SetCurrent(Chinese, Chinese);

		using (Assert.Multiple())
		{
			await Assert.That(before).IsEqualTo(expectedBefore);
			await Assert.That((viewModel.Message, viewModel.MessageType)).IsEqualTo((AppLanguage.Current.DanmakuFileInUse.ToString(DanmakuPath), AppNotificationType.Error));
			await Assert.That(viewModel.Message).IsNotEqualTo(expectedBefore);
		}
	}

	// 重新生成成功后，之前的失败不再随语言回来
	[Test]
	[NotInParallel]
	public async Task RegeneratingAfterAFailureKeepsTheSavedMessageAfterALanguageSwitchAsync(CancellationToken cancellationToken)
	{
		using AppLanguageScope language = new(English, English);
		FakeDanmakuAppService danmaku = new() { ChangeOffset = static (_, _) => throw new UserFriendlyException(new DanmakuFailure.FileInUse(DanmakuPath)) };
		using DanmakuFileViewModel viewModel = new(CreateFile(seconds: [1]), danmaku);
		((ICommand)viewModel.RegenerateCommand).Execute(null);
		await WaitForMessageAsync(viewModel, cancellationToken);
		danmaku.ChangeOffset = static (_, _) => new DanmakuOffsetResult.Updated(null);
		danmaku.OpenFile = static (_, _) => Task.FromResult(CreateFile(seconds: [1]));
		string expected = AppLanguage.Current.DanmakuOffsetSaved;
		((ICommand)viewModel.RegenerateCommand).Execute(null);
		await TestWait.UntilAsync(() => viewModel.Message == expected && !viewModel.IsBusy, "the second regeneration shows its message", cancellationToken);

		AppLanguage.SetCurrent(Chinese, Chinese);

		await Assert.That((viewModel.Message, viewModel.MessageType)).IsEqualTo((expected, AppNotificationType.Success));
	}

	// 导出不受重新生成占用的限制，重新生成还在读文件时导出已经失败，之后的成功消息也要换掉导出的原因
	[Test]
	[NotInParallel]
	public async Task RegeneratingThatFinishesAfterAFailedExportKeepsItsMessageAfterALanguageSwitchAsync(CancellationToken cancellationToken)
	{
		using AppLanguageScope language = new(English, English);
		TaskCompletionSource<DanmakuFileDto> reopened = new(TaskCreationOptions.RunContinuationsAsynchronously);
		FakeDanmakuAppService danmaku = new()
		{
			ChangeOffset = static (_, _) => new DanmakuOffsetResult.Updated(null),
			OpenFile = (_, _) => reopened.Task,
			QueueHighlightExport = static (_, _) => throw new UserFriendlyException(new DanmakuFailure.VideoNotFound(Path.GetFileName(DanmakuPath)))
		};
		using DanmakuFileViewModel viewModel = new(CreateFile(seconds: [1]), danmaku);
		((ICommand)viewModel.RegenerateCommand).Execute(null);
		await TestWait.UntilAsync(() => viewModel.IsBusy, "the regeneration is reading the file", cancellationToken);
		((ICommand)viewModel.ExportHighlightCommand).Execute(viewModel.Highlights.Single());
		await TestWait.UntilAsync(() => viewModel.Message == VideoNotFound, "the export shows its failure", cancellationToken);
		reopened.SetResult(CreateFile(seconds: [1]));
		string expected = AppLanguage.Current.DanmakuOffsetSaved;
		await TestWait.UntilAsync(() => viewModel.Message == expected && !viewModel.IsBusy, "the regeneration shows its message", cancellationToken);

		AppLanguage.SetCurrent(Chinese, Chinese);

		await Assert.That((viewModel.Message, viewModel.MessageType)).IsEqualTo((expected, AppNotificationType.Success));
	}

	// 语言是进程级的；期望文本要在切换之后再取
	[Test]
	[NotInParallel]
	public async Task MissingFFmpegFollowsALanguageSwitchAsync(CancellationToken cancellationToken)
	{
		using AppLanguageScope language = new(English, English);
		FakeDanmakuAppService danmaku = new() { QueueHighlightExport = static (_, _) => throw new UserFriendlyException(new FFmpegFailure.NotFound()) };
		using DanmakuFileViewModel viewModel = new(CreateFile(seconds: [1]), danmaku);
		((ICommand)viewModel.ExportHighlightCommand).Execute(viewModel.Highlights.Single());
		await WaitForMessageAsync(viewModel, cancellationToken);
		string? before = viewModel.Message;
		string expectedBefore = AppLanguage.Current.FFmpegNotFound;

		AppLanguage.SetCurrent(Chinese, Chinese);

		using (Assert.Multiple())
		{
			await Assert.That(before).IsEqualTo(expectedBefore);
			await Assert.That((viewModel.Message, viewModel.MessageType)).IsEqualTo((AppLanguage.Current.FFmpegNotFound, AppNotificationType.Error));
			await Assert.That(viewModel.Message).IsNotEqualTo(expectedBefore);
		}
	}

	// 成功的消息和异常消息原文仍是显示那一刻的文本；FFmpeg 的失败被之后的消息换掉后也不再重新生成
	[Test]
	[NotInParallel]
	[Arguments(true)]
	[Arguments(false)]
	public async Task MessageAfterTheMissingFFmpegKeepsItsTextAfterALanguageSwitchAsync(bool isQueued, CancellationToken cancellationToken)
	{
		using AppLanguageScope language = new(English, English);
		const string output = "room/20261122-200000_标题_001.highlight-000045.flv";
		string expected = isQueued ? AppLanguage.Current.HighlightExportQueued.ToString(Path.GetFileName(output)) : VideoNotFound;
		FakeDanmakuAppService danmaku = new() { QueueHighlightExport = static (_, _) => throw new UserFriendlyException(new FFmpegFailure.NotFound()) };
		using DanmakuFileViewModel viewModel = new(CreateFile(seconds: [1]), danmaku);
		((ICommand)viewModel.ExportHighlightCommand).Execute(viewModel.Highlights.Single());
		await WaitForMessageAsync(viewModel, cancellationToken);
		danmaku.QueueHighlightExport = isQueued ? static (_, _) => output : (_, _) => throw new UserFriendlyException(new DanmakuFailure.Other(expected));
		((ICommand)viewModel.ExportHighlightCommand).Execute(viewModel.Highlights.Single());
		await TestWait.UntilAsync(() => viewModel.Message == expected, "the second export shows its message", cancellationToken);

		AppLanguage.SetCurrent(Chinese, Chinese);

		await Assert.That((viewModel.Message, viewModel.MessageType)).IsEqualTo((expected, isQueued ? AppNotificationType.Success : AppNotificationType.Error));
	}

	[Test]
	public async Task UnexpectedRewriteFailuresAreLeftToTheGlobalHandlerAsync(CancellationToken cancellationToken)
	{
		IOException failure = new("bug");
		FakeDanmakuAppService danmaku = new() { ChangeOffset = (_, _) => throw failure };
		using DanmakuFileViewModel viewModel = new(CreateFile(seconds: [1]), danmaku);
		Task<Exception> reported = viewModel.RegenerateCommand.ThrownExceptions.FirstAsync(cancellationToken);

		((ICommand)viewModel.RegenerateCommand).Execute(null);

		using (Assert.Multiple())
		{
			await Assert.That(await reported).IsSameReferenceAs(failure);
			await Assert.That((viewModel.Message, viewModel.IsBusy)).IsEqualTo((null, false));
		}
	}

	[Test]
	public async Task ExportingAHighlightReportsWhereItGoesAsync(CancellationToken cancellationToken)
	{
		FakeDanmakuAppService danmaku = new();
		DanmakuHighlightDto? exported = null;
		danmaku.QueueHighlightExport = (_, highlight) =>
		{
			exported = highlight;
			return "room/20261122-200000_标题_001.highlight-000045.flv";
		};
		using DanmakuFileViewModel viewModel = new(CreateFile(seconds: [1]), danmaku);

		((ICommand)viewModel.ExportHighlightCommand).Execute(viewModel.Highlights.Single());
		await WaitForMessageAsync(viewModel, cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(exported).IsEqualTo(Highlight);
			await Assert.That((viewModel.Message, viewModel.MessageType)).IsEqualTo((AppLanguage.Current.HighlightExportQueued.ToString("20261122-200000_标题_001.highlight-000045.flv"), AppNotificationType.Success));
		}
	}

	public static IEnumerable<Func<(Exception Failure, string Message)>> ExportFailures()
	{
		yield return static () => (new UserFriendlyException(new FFmpegFailure.NotFound()), AppLanguage.Current.FFmpegNotFound);
	}

	[Test]
	[MethodDataSource(nameof(ExportFailures))]
	public async Task ExportFailuresAreShownWithTheirReasonAsync(Exception failure, string message, CancellationToken cancellationToken)
	{
		FakeDanmakuAppService danmaku = new() { QueueHighlightExport = (_, _) => throw failure };
		using DanmakuFileViewModel viewModel = new(CreateFile(seconds: [1]), danmaku);

		((ICommand)viewModel.ExportHighlightCommand).Execute(viewModel.Highlights.Single());
		await WaitForMessageAsync(viewModel, cancellationToken);

		await Assert.That((viewModel.Message, viewModel.MessageType)).IsEqualTo((message, AppNotificationType.Error));
	}

	[Test]
	public async Task ExportNeedsTheVideoWithTheSameNameAsync()
	{
		using DanmakuFileViewModel viewModel = new(CreateFile(video: null, seconds: [1]), new FakeDanmakuAppService());

		using (Assert.Multiple())
		{
			await Assert.That(viewModel.HasVideo).IsFalse();
			await Assert.That(((ICommand)viewModel.ExportHighlightCommand).CanExecute(viewModel.Highlights.Single())).IsFalse();
		}
	}

	[Test]
	public async Task HighlightWithoutAPhraseIsNamedGenericallyAsync()
	{
		DanmakuHighlightViewModel highlight = new(Highlight with { Phrase = "" });

		await Assert.That((highlight.Phrase, highlight.TimeText)).IsEqualTo((AppLanguage.Current.ChapterHighlightWithoutPhrase, "0:01:00"));
	}

	[Test]
	public async Task SuperChatDeletionsMarkTheSuperChatInsteadOfBeingListedAsync()
	{
		DanmakuSenderDto sender = new(2, "老板", GuardLevel.None, null);
		DanmakuFileDto file = CreateFile() with
		{
			Entries =
			[
				new DanmakuFileEntryDto(TimeSpan.FromSeconds(10), new DanmakuEntryDto.SuperChatDeletion([7])),
				new DanmakuFileEntryDto(TimeSpan.FromSeconds(10), new DanmakuEntryDto.SuperChat(7, sender, "被删", 30_000)),
				new DanmakuFileEntryDto(TimeSpan.FromSeconds(20), new DanmakuEntryDto.SuperChat(8, sender, "留着", 30_000))
			]
		};
		using DanmakuFileViewModel viewModel = new(file, new FakeDanmakuAppService());

		await Assert.That(viewModel.Entries.Select(static entry => (entry.Text, entry.IsDeleted))).IsEquivalentTo([("被删", true), ("留着", false)], CollectionOrdering.Matching);
	}

	private static string VideoNotFound => AppLanguage.Current.DanmakuVideoNotFound.ToString(Path.GetFileName(DanmakuPath));

	private static Task WaitForMessageAsync(DanmakuFileViewModel viewModel, CancellationToken cancellationToken)
	{
		return TestWait.UntilAsync(() => viewModel.Message is not null && !viewModel.IsBusy, "the file has been read and a message is shown", cancellationToken);
	}
}
