using BilibiliLiveRecordDownLoader.Application.Common;
using BilibiliLiveRecordDownLoader.Application.Danmaku;
using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Infrastructure.Danmaku;
using BilibiliLiveRecordDownLoader.Infrastructure.Storage;
using System.Text;

// 先释放以等文件写完再读；await using 兜底中途失败的情况
// ReSharper disable DisposeOnUsingVariable

namespace BilibiliLiveRecordDownLoader.Application.Tests.Danmaku;

/// <summary>
/// 金样写在源码里，按 \n 换行、不含最后一行的换行，比较前统一换行，不受检出时的换行转换影响；
/// 文件头里的程序版本随构建变化，金样里用占位符
/// </summary>
public sealed class DanmakuFileGoldenTest : IDisposable
{
	private const string VersionPlaceholder = "{version}";

	private static readonly TimeZoneInfo LocalZone = TimeZoneInfo.CreateCustomTimeZone("UTC+08", TimeSpan.FromHours(8), "UTC+08", "UTC+08");

	private readonly TestDirectory _directory = new();
	private readonly FakeTimeProvider _time = new(new DateTimeOffset(2024, 5, 6, 12, 0, 0, TimeSpan.Zero));

	public DanmakuFileGoldenTest()
	{
		_time.SetLocalTimeZone(LocalZone);
	}

	public void Dispose()
	{
		_directory.Dispose();
	}

	[Test]
	public async Task MaskedConnectionAndDanmakuCarriedPastTheSegmentEndWithAPositiveOffsetAsync(CancellationToken cancellationToken)
	{
		ControlledTimeline timeline = new() { Duration = static path => TimeSpan.FromSeconds(path.EndsWith("a.flv", StringComparison.Ordinal) ? 10 : 5) };
		await using RoomDanmaku danmaku = Create();
		string first = _directory.Combine("a.flv");
		string second = _directory.Combine("b.flv");
		danmaku.SetRecording(true);
		danmaku.OnReceived(Connected());
		danmaku.OnReceived(LoginNotice());
		danmaku.OnVideoStarted(timeline, first, Run(TimeSpan.FromMilliseconds(2500)));

		Place(timeline, 0, first, 1);
		danmaku.OnReceived(Comment("<b>转义 & \"引号\"</b>", "a1b2c3d4"));
		Place(timeline, 0, first, 2.25);
		danmaku.OnReceived(new DanmakuMessage.SuperChat(9001, Sender(0, "醒目"), "醒目留言\n第二行", 30000, TimeSpan.FromSeconds(60)) { ReceivedAt = ReceivedNow() });
		Place(timeline, 0, first, 3.5);
		danmaku.OnReceived(new DanmakuMessage.Gift(Sender(0, "送礼"), "小心心", 3, 0) { ReceivedAt = ReceivedNow() });
		Place(timeline, 0, first, 4.75);
		danmaku.OnReceived(new DanmakuMessage.GuardBought(Sender(0, "上舰"), GuardLevel.Captain, 1, 138000, true) { ReceivedAt = ReceivedNow() });
		Place(timeline, 0, first, 5);
		danmaku.OnReceived(new DanmakuMessage.SuperChatDeleted([9001, 9002]) { ReceivedAt = ReceivedNow() });
		Place(timeline, 0, first, 6.125);
		danmaku.OnReceived(Comment("节奏风暴", "", isStorm: true));
		Place(timeline, 0, first, 8.5);
		danmaku.OnReceived(Comment("推过末尾", "0f0f0f0f"));

		await WaitForFileAsync("a.xml", cancellationToken);
		_time.Advance(TimeSpan.FromSeconds(10));
		Task<DanmakuSegment?> closed = danmaku.CompleteSegment(first);
		danmaku.OnSegmentStarted(second);
		await closed.WaitAsync(cancellationToken);
		Place(timeline, 1, second, 1);
		danmaku.OnReceived(Comment("第二段", "0f0f0f0f"));
		// 加上偏移后落在最后一段末尾之后，不写
		Place(timeline, 1, second, 3.5);
		danmaku.OnReceived(Comment("超出录像", "0f0f0f0f"));
		Task<DanmakuSegment?> last = danmaku.CompleteSegment(second);
		danmaku.OnVideoEnded();
		await last.WaitAsync(cancellationToken);
		await danmaku.DisposeAsync();

		using (Assert.Multiple())
		{
			await Assert.That(Files()).IsEquivalentTo(["a.xml", "b.xml"], CollectionOrdering.Matching);
			await AssertFileAsync("a.xml", """
				<?xml version="1.0" encoding="utf-8"?>
				<i>
				  <chatserver>chat.bilibili.com</chatserver><chatid>0</chatid><mission>0</mission><maxlimit>0</maxlimit><state>0</state><real_name>0</real_name><source>k-v</source>
				  <BilibiliLiveRecordDownLoader version="{version}" room_id="1" short_id="6" streamer="主播" title="测试标题" area="虚拟主播" parent_area="虚拟" live_id="live-1" live_start_time="2024-05-06T19:30:00.000+08:00" record_start_time="2024-05-06T20:00:00.000+08:00" offset="2.500" />
				  <connection ts="0.000" anonymous="true" masked="true" />
				  <d p="3.500,1,25,16777215,1714996800,0,a1b2c3d4,0" uid="0" user="观众">&lt;b&gt;转义 &amp; &quot;引号&quot;&lt;/b&gt;</d>
				  <sc ts="4.750" uid="0" user="醒目" price="30000" time="60" id="9001">醒目留言&#xA;第二行</sc>
				  <gift ts="6.000" uid="0" user="送礼" giftname="小心心" giftcount="3" price="0" />
				  <guard ts="7.250" uid="0" user="上舰" level="3" count="1" price="138000" renewal="1" />
				  <sc_delete ts="7.500" ids="9001,9002" />
				  <d p="8.625,1,25,16777215,1714996800,0,0,0" uid="0" user="观众" storm="1">节奏风暴</d>
				</i>
				""", cancellationToken);
			await AssertFileAsync("b.xml", """
				<?xml version="1.0" encoding="utf-8"?>
				<i>
				  <chatserver>chat.bilibili.com</chatserver><chatid>0</chatid><mission>0</mission><maxlimit>0</maxlimit><state>0</state><real_name>0</real_name><source>k-v</source>
				  <BilibiliLiveRecordDownLoader version="{version}" room_id="1" short_id="6" streamer="主播" title="测试标题" area="虚拟主播" parent_area="虚拟" live_id="live-1" live_start_time="2024-05-06T19:30:00.000+08:00" record_start_time="2024-05-06T20:00:10.000+08:00" offset="2.500" />
				  <connection ts="0.000" anonymous="true" masked="true" />
				  <d p="1.000,1,25,16777215,1714996800,0,0f0f0f0f,0" uid="0" user="观众">推过末尾</d>
				  <d p="3.500,1,25,16777215,1714996800,0,0f0f0f0f,0" uid="0" user="观众">第二段</d>
				</i>
				""", cancellationToken);
		}
	}

	[Test]
	public async Task DisconnectionGapsAcrossSegmentsWithANegativeOffsetAsync(CancellationToken cancellationToken)
	{
		ControlledTimeline timeline = new() { Duration = static path => TimeSpan.FromSeconds(path.EndsWith("a.flv", StringComparison.Ordinal) ? 10 : 8) };
		await using RoomDanmaku danmaku = Create();
		string first = _directory.Combine("a.flv");
		string second = _directory.Combine("b.flv");
		danmaku.SetRecording(true);
		danmaku.OnReceived(Connected());
		danmaku.OnReceived(LoginNotice());
		danmaku.OnVideoStarted(timeline, first, Run(TimeSpan.FromMilliseconds(-1500)));

		Place(timeline, 0, first, 1);
		danmaku.OnReceived(Comment("推到开头之前", "a1b2c3d4"));
		Place(timeline, 0, first, 4);
		danmaku.OnReceived(Comment("断线之前", "a1b2c3d4"));
		Place(timeline, 0, first, 6);
		danmaku.OnDisconnected();

		await WaitForFileAsync("a.xml", cancellationToken);
		_time.Advance(TimeSpan.FromSeconds(10));
		Task<DanmakuSegment?> closed = danmaku.CompleteSegment(first);
		danmaku.OnSegmentStarted(second);
		await closed.WaitAsync(cancellationToken);

		await WaitForFileAsync("b.xml", cancellationToken);
		_time.Advance(TimeSpan.FromSeconds(3));
		danmaku.OnReceived(Connected());
		Place(timeline, 1, second, 3);
		danmaku.OnReceived(LoginNotice());
		Place(timeline, 1, second, 4);
		danmaku.OnReceived(Comment("重连之后", "a1b2c3d4"));
		Place(timeline, 1, second, 5);
		danmaku.OnTitleChanged("新标题");
		Place(timeline, 1, second, 6);
		danmaku.OnDisconnected();
		Task<DanmakuSegment?> last = danmaku.CompleteSegment(second);
		danmaku.OnVideoEnded();
		await last.WaitAsync(cancellationToken);
		await danmaku.DisposeAsync();

		using (Assert.Multiple())
		{
			await Assert.That(Files()).IsEquivalentTo(["a.xml", "b.xml"], CollectionOrdering.Matching);
			await AssertFileAsync("a.xml", """
				<?xml version="1.0" encoding="utf-8"?>
				<i>
				  <chatserver>chat.bilibili.com</chatserver><chatid>0</chatid><mission>0</mission><maxlimit>0</maxlimit><state>0</state><real_name>0</real_name><source>k-v</source>
				  <BilibiliLiveRecordDownLoader version="{version}" room_id="1" short_id="6" streamer="主播" title="测试标题" area="虚拟主播" parent_area="虚拟" live_id="live-1" live_start_time="2024-05-06T19:30:00.000+08:00" record_start_time="2024-05-06T20:00:00.000+08:00" offset="-1.500" />
				  <connection ts="0.000" anonymous="true" masked="true" />
				  <d p="0.000,1,25,16777215,1714996800,0,a1b2c3d4,0" uid="0" user="观众">推到开头之前</d>
				  <d p="2.500,1,25,16777215,1714996800,0,a1b2c3d4,0" uid="0" user="观众">断线之前</d>
				  <gap start="4.500" end="10.000" />
				</i>
				""", cancellationToken);
			await AssertFileAsync("b.xml", """
				<?xml version="1.0" encoding="utf-8"?>
				<i>
				  <chatserver>chat.bilibili.com</chatserver><chatid>0</chatid><mission>0</mission><maxlimit>0</maxlimit><state>0</state><real_name>0</real_name><source>k-v</source>
				  <BilibiliLiveRecordDownLoader version="{version}" room_id="1" short_id="6" streamer="主播" title="测试标题" area="虚拟主播" parent_area="虚拟" live_id="live-1" live_start_time="2024-05-06T19:30:00.000+08:00" record_start_time="2024-05-06T20:00:10.000+08:00" offset="-1.500" />
				  <gap start="0.000" end="1.500" />
				  <connection ts="1.500" anonymous="true" masked="true" />
				  <d p="2.500,1,25,16777215,1714996800,0,a1b2c3d4,0" uid="0" user="观众">重连之后</d>
				  <title ts="3.500">新标题</title>
				  <gap start="4.500" end="8.000" />
				</i>
				""", cancellationToken);
		}
	}

	[Test]
	public async Task TextOnlyFilesSplitOnTitleChangeWithRawMessagesAsync(CancellationToken cancellationToken)
	{
		await using RoomDanmaku danmaku = Create();
		danmaku.SetRecording(true);
		danmaku.OnReceived(Connected());
		danmaku.OnReceived(LoginNotice());
		await danmaku.CompleteSegment(_directory.Combine("barrier.flv")).WaitAsync(cancellationToken);

		_time.Advance(TimeSpan.FromSeconds(1));
		danmaku.StartTextOnly(Run(TimeSpan.Zero, saveRaw: true, splitOnTitleChange: true));
		await WaitForFileAsync("1/20240506_200001_测试标题.xml", cancellationToken);
		_time.Advance(TimeSpan.FromSeconds(1.5));
		danmaku.OnReceived(Raw("DANMU_MSG", """{"cmd":"DANMU_MSG","info":["你好"]}"""));
		danmaku.OnReceived(Comment("你好", "a1b2c3d4"));
		_time.Advance(TimeSpan.FromSeconds(1));
		danmaku.OnReceived(Raw("SUPER_CHAT_MESSAGE", "{\"cmd\":\"SUPER_CHAT_MESSAGE\",\n  \"data\": {\"message\": \"醒目留言\"}}"));
		danmaku.OnReceived(new DanmakuMessage.SuperChat(9001, Sender(0, "醒目"), "醒目留言", 30000, TimeSpan.FromSeconds(60)) { ReceivedAt = ReceivedNow() });
		_time.Advance(TimeSpan.FromSeconds(1));
		danmaku.OnTitleChanged("第二个标题");
		await WaitForFileAsync("1/20240506_200004_第二个标题.xml", cancellationToken);
		_time.Advance(TimeSpan.FromSeconds(0.5));
		danmaku.OnReceived(Raw("SEND_GIFT", """{"cmd":"SEND_GIFT"}"""));
		danmaku.OnReceived(new DanmakuMessage.Gift(Sender(0, "送礼"), "辣条", 10, 1000) { ReceivedAt = ReceivedNow() });
		_time.Advance(TimeSpan.FromSeconds(1));
		danmaku.OnDisconnected();
		_time.Advance(TimeSpan.FromSeconds(1));
		danmaku.StopTextOnly();
		danmaku.EndSession();
		await danmaku.DisposeAsync();

		using (Assert.Multiple())
		{
			await Assert.That(Files()).IsEquivalentTo(["1/20240506_200001_测试标题.danmaku.jsonl", "1/20240506_200001_测试标题.xml", "1/20240506_200004_第二个标题.xml"], CollectionOrdering.Matching);
			await AssertFileAsync("1/20240506_200001_测试标题.xml", """
				<?xml version="1.0" encoding="utf-8"?>
				<i>
				  <chatserver>chat.bilibili.com</chatserver><chatid>0</chatid><mission>0</mission><maxlimit>0</maxlimit><state>0</state><real_name>0</real_name><source>k-v</source>
				  <BilibiliLiveRecordDownLoader version="{version}" room_id="1" short_id="6" streamer="主播" title="测试标题" area="虚拟主播" parent_area="虚拟" live_id="live-1" live_start_time="2024-05-06T19:30:00.000+08:00" record_start_time="2024-05-06T20:00:01.000+08:00" offset="0.000" />
				  <connection ts="0.000" anonymous="true" masked="true" />
				  <d p="1.500,1,25,16777215,1714996800,0,a1b2c3d4,0" uid="0" user="观众">你好</d>
				  <sc ts="2.500" uid="0" user="醒目" price="30000" time="60" id="9001">醒目留言</sc>
				</i>
				""", cancellationToken);
			await AssertFileAsync("1/20240506_200004_第二个标题.xml", """
				<?xml version="1.0" encoding="utf-8"?>
				<i>
				  <chatserver>chat.bilibili.com</chatserver><chatid>0</chatid><mission>0</mission><maxlimit>0</maxlimit><state>0</state><real_name>0</real_name><source>k-v</source>
				  <BilibiliLiveRecordDownLoader version="{version}" room_id="1" short_id="6" streamer="主播" title="第二个标题" area="虚拟主播" parent_area="虚拟" live_id="live-1" live_start_time="2024-05-06T19:30:00.000+08:00" record_start_time="2024-05-06T20:00:04.500+08:00" offset="0.000" />
				  <connection ts="0.000" anonymous="true" masked="true" />
				  <gift ts="0.500" uid="0" user="送礼" giftname="辣条" giftcount="10" price="1000" />
				  <gap start="1.500" end="2.500" />
				</i>
				""", cancellationToken);
			await AssertFileAsync("1/20240506_200001_测试标题.danmaku.jsonl", """
				{"t":1714996800000,"cmd":"@connected","raw":{"anonymous":true,"masked":true}}
				{"t":1714996802500,"cmd":"DANMU_MSG","raw":{"cmd":"DANMU_MSG","info":["你好"]}}
				{"t":1714996803500,"cmd":"SUPER_CHAT_MESSAGE","raw":{"cmd":"SUPER_CHAT_MESSAGE","data":{"message":"醒目留言"}}}
				{"t":1714996805000,"cmd":"SEND_GIFT","raw":{"cmd":"SEND_GIFT"}}
				{"t":1714996806000,"cmd":"@disconnected","raw":null}
				""", cancellationToken);
		}
	}

	private static void Place(ControlledTimeline timeline, int segment, string path, double seconds)
	{
		timeline.Next().SetResult(new TimelinePosition(segment, path, TimeSpan.FromSeconds(seconds)));
	}

	// 写入者用"当前时刻减去排进队列以来的时长"推算文件的开始时刻，两次读时钟之间推进假时钟会让开始时刻差出推进的量；
	// 推进前先等文件建好，文件建好时开始时刻已经算完
	private Task WaitForFileAsync(string relativePath, CancellationToken cancellationToken)
	{
		string path = _directory.Combine(relativePath);
		return TestWait.UntilAsync(() => File.Exists(path), $"{relativePath} is created", cancellationToken);
	}

	private RoomDanmaku Create()
	{
		return new RoomDanmaku(1, new DanmakuFileStore(_time), new RecordingFileSystem(), _time, NullLogger.Instance, static () => { });
	}

	private DanmakuRun Run(TimeSpan offset, bool saveRaw = false, bool splitOnTitleChange = false)
	{
		DanmakuProfile profile = new(true, true, DanmakuGiftMode.All, true, offset, false, false, saveRaw, false);
		DanmakuRunSettings settings = new(profile, _directory.Root, true, splitOnTitleChange);
		return new DanmakuRun(static () => new DanmakuFileHeader { RoomId = 1, ShortId = 6, Streamer = "主播", Title = "测试标题", Area = "虚拟主播", ParentArea = "虚拟", LiveId = "live-1", LiveStartTime = new DateTimeOffset(2024, 5, 6, 19, 30, 0, TimeSpan.FromHours(8)) }, _ => ValueTask.FromResult(settings));
	}

	private string[] Files()
	{
		return [.. Directory.GetFiles(_directory.Root, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(_directory.Root, path).Replace('\\', '/')).Order(StringComparer.Ordinal)];
	}

	private async Task AssertFileAsync(string relativePath, string golden, CancellationToken cancellationToken)
	{
		byte[] actual = await File.ReadAllBytesAsync(_directory.Combine(relativePath), cancellationToken);
		string expected = golden.ReplaceLineEndings("\n").Replace(VersionPlaceholder, AppVersion.Current, StringComparison.Ordinal) + "\n";

		// 先比文本便于看出差在哪里，再比字节确认编码和换行
		await Assert.That(Encoding.UTF8.GetString(actual)).IsEqualTo(expected);
		await Assert.That(actual).IsEquivalentTo(new UTF8Encoding(false).GetBytes(expected), CollectionOrdering.Matching);
	}

	private DanmakuReceiveTime ReceivedNow()
	{
		return new DanmakuReceiveTime(_time.GetTimestamp(), _time.GetUtcNow());
	}

	private static DanmakuSender Sender(long userId, string name)
	{
		return new DanmakuSender(userId, name, GuardLevel.None, null);
	}

	private DanmakuMessage.Connected Connected()
	{
		return new DanmakuMessage.Connected(0) { ReceivedAt = ReceivedNow() };
	}

	private DanmakuMessage.LoginNotice LoginNotice()
	{
		return new DanmakuMessage.LoginNotice { ReceivedAt = ReceivedNow() };
	}

	private DanmakuMessage.Raw Raw(string command, string json)
	{
		return new DanmakuMessage.Raw(command, Encoding.UTF8.GetBytes(json)) { ReceivedAt = ReceivedNow() };
	}

	private DanmakuMessage.Comment Comment(string text, string userHash, bool isStorm = false)
	{
		return new DanmakuMessage.Comment(Sender(0, "观众"), text, 1, 25, 0xFFFFFF, new DateTimeOffset(2024, 5, 6, 20, 0, 0, TimeSpan.FromHours(8)), userHash, isStorm) { ReceivedAt = ReceivedNow() };
	}
}
