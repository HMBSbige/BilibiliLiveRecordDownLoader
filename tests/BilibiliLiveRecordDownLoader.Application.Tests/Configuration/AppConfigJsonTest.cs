using System.Text.Json;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Configuration;

// 配置文件里的属性名和枚举名一改，已有的配置就读不回来
public sealed class AppConfigJsonTest
{
	private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

	private static string Normalize(string json)
	{
		return JsonNode.Parse(json)?.ToJsonString(Indented) ?? "null";
	}

	private static async Task AssertSnapshotAsync(AppConfig config, string expected)
	{
		string written = JsonSerializer.Serialize(config, AppConfigJsonContext.Default.AppConfig);
		AppConfig? read = JsonSerializer.Deserialize(expected, AppConfigJsonContext.Default.AppConfig);

		using (Assert.Multiple())
		{
			await Assert.That(Normalize(written)).IsEqualTo(Normalize(expected));
			await Assert.That(read).IsNotNull();
			await Assert.That(Normalize(JsonSerializer.Serialize(read, AppConfigJsonContext.Default.AppConfig))).IsEqualTo(Normalize(expected));
		}
	}

	[Test]
	public async Task DefaultConfigMatchesTheSnapshotAsync()
	{
		AppConfig config = AppConfig.CreateDefault();
		config.RecordDirectory = "records";

		await AssertSnapshotAsync
		(
			config,
			"""
			{
				"Theme": "FollowSystem",
				"AutoCheckUpdate": true,
				"IncludePreRelease": false,
				"WindowWidth": 1280,
				"WindowHeight": 720,
				"RoomSortOrder": "Status",
				"RecordDirectory": "records",
				"AutoRenewCookie": true,
				"UseSystemProxy": false,
				"CodecPriority": ["Avc", "Hevc", "Av1"],
				"FormatPriority": ["Fmp4", "Ts", "Flv"],
				"StreamHostSelection": "FirstResponse",
				"ConvertToMp4": false,
				"DeleteAfterConvert": false,
				"SplitMode": "None",
				"SplitDuration": "01:00:00",
				"SplitSizeMebibytes": 4000,
				"SplitOnTitleChange": false,
				"IncludeTitleInFileName": true,
				"NotifyOnRecordingError": true,
				"NotifyOnTitleChange": false,
				"RemoveFillerData": false,
				"RecordSuperChats": true,
				"GiftMode": "None",
				"RecordGuards": true,
				"DanmakuOffset": "00:00:00",
				"GenerateDanmakuSubtitle": true,
				"ShowPaidMessagesInSubtitle": true,
				"SaveRawDanmaku": false,
				"WriteChaptersOnConvert": false,
				"Rooms": []
			}
			"""
		);
	}

	[Test]
	public async Task EveryEnumSettingIsWrittenByNameAsync()
	{
		AppConfig config = AppConfig.CreateDefault();
		config.RecordDirectory = "records";
		config.Theme = AppTheme.Light;
		config.RoomSortOrder = RoomSortOrder.Custom;
		config.CodecPriority = [StreamCodec.Av1, StreamCodec.Hevc];
		config.FormatPriority = [StreamFormat.Flv, StreamFormat.Ts];
		config.StreamHostSelection = StreamHostSelection.FastestResponse;
		config.SplitMode = RecordingSplitMode.Size;
		config.GiftMode = DanmakuGiftMode.Paid;
		config.Rooms = [new RoomConfig { RoomId = 732, Quality = StreamQuality.OriginalTrueColor, CodecPriority = [StreamCodec.Hevc], FormatPriority = [StreamFormat.Fmp4], SplitMode = RecordingSplitMode.Duration }];

		await AssertSnapshotAsync
		(
			config,
			"""
			{
				"Theme": "Light",
				"AutoCheckUpdate": true,
				"IncludePreRelease": false,
				"WindowWidth": 1280,
				"WindowHeight": 720,
				"RoomSortOrder": "Custom",
				"RecordDirectory": "records",
				"AutoRenewCookie": true,
				"UseSystemProxy": false,
				"CodecPriority": ["Av1", "Hevc"],
				"FormatPriority": ["Flv", "Ts"],
				"StreamHostSelection": "FastestResponse",
				"ConvertToMp4": false,
				"DeleteAfterConvert": false,
				"SplitMode": "Size",
				"SplitDuration": "01:00:00",
				"SplitSizeMebibytes": 4000,
				"SplitOnTitleChange": false,
				"IncludeTitleInFileName": true,
				"NotifyOnRecordingError": true,
				"NotifyOnTitleChange": false,
				"RemoveFillerData": false,
				"RecordSuperChats": true,
				"GiftMode": "Paid",
				"RecordGuards": true,
				"DanmakuOffset": "00:00:00",
				"GenerateDanmakuSubtitle": true,
				"ShowPaidMessagesInSubtitle": true,
				"SaveRawDanmaku": false,
				"WriteChaptersOnConvert": false,
				"Rooms": [
					{
						"RoomId": 732,
						"IsRecordingEnabled": true,
						"IsNotificationEnabled": false,
						"IsDanmakuEnabled": false,
						"Quality": 25000,
						"CodecPriority": ["Hevc"],
						"FormatPriority": ["Fmp4"],
						"SplitMode": "Duration",
						"StatusCheckInterval": "00:05:00",
						"DanmuReconnectDelay": "00:00:02",
						"StreamReconnectDelay": "00:00:06",
						"StreamConnectTimeout": "00:00:05",
						"StreamIdleTimeout": "00:00:10"
					}
				]
			}
			"""
		);
	}
}
