using Microsoft.Extensions.Logging;
using System.Text;
using System.Text.Json;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Configuration;

public sealed class AppConfigJsonCleanupTest
{
	private const string ConfigPath = "config.json";

	[Test]
	public async Task OnlyUnreadableValuesAreDroppedAndEachIsLoggedAsync()
	{
		JsonObject root = Parse
		(
			"""
			{
				"theme": "Future",
				"Cookie": "a=1",
				"CodecPriority": ["Hevc", "Future", "Avc"],
				"SplitDuration": 42,
				"Rooms": [{ "RoomId": 1, "Quality": "Future", "IsNotificationEnabled": true, "FormatPriority": ["Ts", null] }, 5, { "RoomId": 2 }],
				"Retired": 1
			}
			"""
		);
		ListLogger logger = new();

		AppConfig config = AppConfigJson.DeserializeSkippingInvalidValues(root, ConfigPath, logger);

		using (Assert.Multiple())
		{
			await Assert.That(config.Theme).IsEqualTo(new AppConfig().Theme);
			await Assert.That(config.Cookie).IsEqualTo("a=1");
			await Assert.That(config.CodecPriority).IsEquivalentTo([StreamCodec.Hevc, StreamCodec.Avc], CollectionOrdering.Matching);
			await Assert.That(config.SplitDuration).IsEqualTo(new AppConfig().SplitDuration);
			await Assert.That(config.Rooms.Select(static room => room.RoomId)).IsEquivalentTo([1L, 2L], CollectionOrdering.Matching);
			await Assert.That((config.Rooms[0].Quality, config.Rooms[0].IsNotificationEnabled)).IsEqualTo((new RoomConfig().Quality, true));
			await Assert.That(config.Rooms[0].FormatPriority).IsEquivalentTo([StreamFormat.Ts], CollectionOrdering.Matching);
			await Assert.That(root.Select(static property => property.Key)).IsEquivalentTo(["Cookie", "CodecPriority", "Rooms", "Retired"], CollectionOrdering.Matching);
			await Assert.That(logger.Entries).IsEquivalentTo
			(
				[
					(LogLevel.Warning, "Config value Theme in config.json is invalid and was reset to its default"),
					(LogLevel.Warning, "Config value CodecPriority[1] in config.json is invalid and was reset to its default"),
					(LogLevel.Warning, "Config value SplitDuration in config.json is invalid and was reset to its default"),
					(LogLevel.Warning, "Config value Rooms[1] in config.json is invalid and was reset to its default"),
					(LogLevel.Warning, "Config value Rooms[0].Quality in config.json is invalid and was reset to its default"),
					(LogLevel.Warning, "Config value Rooms[0].FormatPriority[1] in config.json is invalid and was reset to its default")
				],
				CollectionOrdering.Matching
			);
		}
	}

	[Test]
	public async Task ReadableConfigIsLeftUntouchedAsync()
	{
		JsonObject root = Parse("""{ "Theme": "Dark", "Rooms": [{ "RoomId": 1 }] }""");
		string before = root.ToJsonString();
		ListLogger logger = new();

		AppConfig config = AppConfigJson.DeserializeSkippingInvalidValues(root, ConfigPath, logger);

		using (Assert.Multiple())
		{
			await Assert.That(config.Theme).IsEqualTo(AppTheme.Dark);
			await Assert.That(root.ToJsonString()).IsEqualTo(before);
			await Assert.That(logger.Entries).IsEmpty();
		}
	}

	// 空字符串和没写一样按默认值处理，房间里的默认值也不写
	[Test]
	public async Task PersistedNodeLeavesOutDefaultValuesOfTheConfigAndEveryRoomAsync()
	{
		AppConfig config = AppConfig.CreateDefault() with
		{
			Theme = AppTheme.Dark,
			Cookie = string.Empty,
			Rooms = [new RoomConfig { RoomId = 732, SplitMode = RecordingSplitMode.Size }, new RoomConfig { RoomId = 1 }]
		};

		JsonObject node = AppConfigJson.ToPersistedNode(config);
		JsonArray rooms = node[nameof(AppConfig.Rooms)] as JsonArray ?? [];

		using (Assert.Multiple())
		{
			await Assert.That(node.Select(static property => property.Key)).IsEquivalentTo([nameof(AppConfig.Theme), nameof(AppConfig.Rooms)], CollectionOrdering.Matching);
			await Assert.That(rooms.Count).IsEqualTo(2);
			await Assert.That(Keys(rooms[0])).IsEquivalentTo([nameof(RoomConfig.RoomId), nameof(RoomConfig.SplitMode)], CollectionOrdering.Matching);
			await Assert.That(Keys(rooms[1])).IsEquivalentTo([nameof(RoomConfig.RoomId)], CollectionOrdering.Matching);
		}
	}

	// 配置允许手改：缩进用 tab，非 ASCII 字符原样写出
	[Test]
	public async Task PersistedNodeIsWrittenReadablyAsync()
	{
		AppConfig config = AppConfig.CreateDefault() with
		{
			RecordDirectory = "录播",
			Rooms = [new RoomConfig { RoomId = 732, SplitMode = RecordingSplitMode.Size }]
		};

		using MemoryStream stream = new();

		using (Utf8JsonWriter writer = new(stream, AppConfigJson.WriterOptions))
		{
			AppConfigJson.ToPersistedNode(config).WriteTo(writer);
		}

		string expected = """
			{
				"RecordDirectory": "录播",
				"Rooms": [
					{
						"RoomId": 732,
						"SplitMode": "Size"
					}
				]
			}
			""".ReplaceLineEndings(Environment.NewLine);

		await Assert.That(Encoding.UTF8.GetString(stream.ToArray())).IsEqualTo(expected);
	}

	private static JsonObject Parse(string json)
	{
		return JsonNode.Parse(json, documentOptions: AppConfigJson.DocumentOptions) as JsonObject ?? throw new InvalidOperationException("Not a JSON object.");
	}

	private static IEnumerable<string> Keys(JsonNode? node)
	{
		return node is JsonObject item ? item.Select(static property => property.Key) : [];
	}

	private sealed class ListLogger : ILogger
	{
		private readonly List<(LogLevel Level, string Message)> _entries = [];

		public IReadOnlyList<(LogLevel Level, string Message)> Entries => _entries;

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull
		{
			return null;
		}

		public bool IsEnabled(LogLevel logLevel)
		{
			return true;
		}

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
		{
			_entries.Add((logLevel, formatter(state, exception)));
		}
	}
}
