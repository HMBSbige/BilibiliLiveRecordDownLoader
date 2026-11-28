using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.Views.Infrastructure;
using Serilog.Events;
using Serilog.Parsing;
using System.Globalization;

namespace BilibiliLiveRecordDownLoader.Application.Tests;

// 房间循环在切换语言之前就已启动，之后生成的文本也要和模板一样跟随新的语言和格式
[NotInParallel]
public sealed class LanguageSwitchTest
{
	private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
	private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");
	// 小数点是逗号，和两种界面语言的默认格式都不同，能看出数字按的是格式区域性
	private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

	[Test]
	public async Task WriteFailureIsFormattedWithTheNewFormatCultureAsync()
	{
		using AppLanguageScope language = new(English, English);

		string text = await ProduceAfterSwitchAsync(static () => new RecordingWriteFailure.DrainTimedOut(TimeSpan.FromSeconds(1.5)).DisplayText);

		await Assert.That(text).IsEqualTo(AppLanguage.Current.RecordingWriteDrainTimedOut.ToString("1,5"));
	}

	[Test]
	public async Task QualityIsNamedForTheNewInterfaceLanguageAsync()
	{
		using AppLanguageScope language = new(English, English);

		string name = await ProduceAfterSwitchAsync(static () => StreamQuality.OriginalTrueColor.GetDisplayName("2K 原画"));

		await Assert.That(name).IsEqualTo("2K 原画");
	}

	[Test]
	public async Task LogPageRendersWithTheNewFormatCultureAsync()
	{
		using AppLanguageScope language = new(English, English);
		LogStoreSink sink = new();

		string message = await ProduceAfterSwitchAsync(() =>
		{
			sink.Emit(new LogEvent(DateTimeOffset.UtcNow, LogEventLevel.Information, null, new MessageTemplateParser().Parse("{Seconds}"), [new LogEventProperty("Seconds", new ScalarValue(1.5))]));
			return sink.GetEntries().Single().Message;
		});

		await Assert.That(message).IsEqualTo("1,5");
	}

	// 流在切换之前启动，带着启动时的区域性，切换之后才生成文本
	private static async Task<string> ProduceAfterSwitchAsync(Func<string> produce)
	{
		TaskCompletionSource switched = new(TaskCreationOptions.RunContinuationsAsynchronously);
		Task<string> produced = Task.Run(async () =>
		{
			await switched.Task;
			return produce();
		});

		AppLanguage.SetCurrent(Chinese, German);
		switched.SetResult();
		return await produced;
	}
}
