using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json.Serialization.Metadata;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Configuration;

internal static partial class AppConfigJson
{
	// 逐项清理用的 JsonObject 遇到重复的键会抛 ArgumentException，解析时就拒绝
	public static readonly JsonDocumentOptions DocumentOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, AllowDuplicateProperties = false };

	// 配置允许手改，非 ASCII 字符原样写出；文件不会嵌进网页，不需要 HTML 转义
	public static readonly JsonWriterOptions WriterOptions = new() { Indented = true, IndentCharacter = '\t', IndentSize = 1, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

	private static readonly JsonObject DefaultNode = SerializeToJsonObject(AppConfig.CreateDefault(), AppConfigJsonContext.Default.AppConfig);
	private static readonly JsonObject DefaultRoomNode = SerializeToJsonObject(new RoomConfig(), AppConfigJsonContext.Default.RoomConfig);

	// 会改动 root：读不出的值从中删掉，path 只用于日志
	public static AppConfig DeserializeSkippingInvalidValues(JsonObject root, string path, ILogger logger)
	{
		RemoveInvalidValues(root, AppConfigJsonContext.Default.AppConfig, string.Empty, path, logger);
		return root.Deserialize(AppConfigJsonContext.Default.AppConfig) ?? throw new UnreachableException();
	}

	// 不写默认值，以后调整默认值对老房间同样生效
	public static JsonObject ToPersistedNode(AppConfig config)
	{
		JsonObject node = SerializeToJsonObject(config, AppConfigJsonContext.Default.AppConfig);
		RemoveDefaults(node, DefaultNode);

		if (node[nameof(AppConfig.Rooms)] is JsonArray rooms)
		{
			foreach (JsonObject room in rooms.OfType<JsonObject>())
			{
				RemoveDefaults(room, DefaultRoomNode);
			}
		}

		return node;
	}

	private static void RemoveInvalidValues(JsonObject node, JsonTypeInfo typeInfo, string prefix, string path, ILogger logger)
	{
		foreach ((string key, JsonNode? value) in node.ToArray())
		{
			if (typeInfo.Properties.FirstOrDefault(candidate => string.Equals(candidate.Name, key, StringComparison.OrdinalIgnoreCase)) is not { } property
				|| AppConfigJsonContext.Default.GetTypeInfo(property.PropertyType) is not { } propertyTypeInfo)
			{
				continue;
			}

			string name = prefix + property.Name;

			// 列表里读不出的项只丢这一项，保留其余项和用户排好的顺序
			if (value is JsonArray items && propertyTypeInfo is { Kind: JsonTypeInfoKind.Enumerable, ElementType: { } elementType } && AppConfigJsonContext.Default.GetTypeInfo(elementType) is { } elementTypeInfo)
			{
				for (int i = items.Count - 1; i >= 0; i--)
				{
					if (items[i] is JsonObject item && elementTypeInfo.Kind is JsonTypeInfoKind.Object)
					{
						RemoveInvalidValues(item, elementTypeInfo, $"{name}[{i}].", path, logger);
					}
					else if (items[i] is null || !CanRead(items[i], elementTypeInfo))
					{
						LogInvalidValue(logger, $"{name}[{i}]", path);
						items.RemoveAt(i);
					}
				}
			}

			if (!CanRead(value, propertyTypeInfo))
			{
				LogInvalidValue(logger, name, path);
				node.Remove(key);
			}
		}
	}

	private static bool CanRead(JsonNode? value, JsonTypeInfo typeInfo)
	{
		try
		{
			_ = value.Deserialize(typeInfo);
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	private static void RemoveDefaults(JsonObject node, JsonObject defaults)
	{
		foreach ((string key, JsonNode? value) in node.ToArray())
		{
			if (JsonNode.DeepEquals(Normalize(value), Normalize(defaults[key])))
			{
				node.Remove(key);
			}
		}

		return;

		static JsonNode? Normalize(JsonNode? node)
		{
			return node?.GetValueKind() is JsonValueKind.String && string.IsNullOrEmpty(node.GetValue<string>()) ? null : node;
		}
	}

	private static JsonObject SerializeToJsonObject<T>(T value, JsonTypeInfo<T> typeInfo)
	{
		return JsonSerializer.SerializeToNode(value, typeInfo) as JsonObject ?? throw new InvalidOperationException($"Serialized {typeof(T).Name} is not a JSON object.");
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Config value {Name} in {Path} is invalid and was reset to its default")]
	private static partial void LogInvalidValue(ILogger logger, string name, string path);
}
