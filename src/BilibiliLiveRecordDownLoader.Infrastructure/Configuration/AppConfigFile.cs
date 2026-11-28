namespace BilibiliLiveRecordDownLoader.Infrastructure.Configuration;

// 只管配置文件的布局和读写；状态和恢复的决策在 AppConfigManager，调用都在它的锁里
internal sealed partial class AppConfigFile(string configPath, TimeProvider timeProvider, ILogger<AppConfigManager> logger)
{
	private const int ReadAttempts = 3;
	private const UnixFileMode PrivateFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
	private const UnixFileMode PrivateDirectoryMode = PrivateFileMode | UnixFileMode.UserExecute;

	private static readonly TimeSpan ReadRetryDelay = TimeSpan.FromMilliseconds(200);

	public string ConfigPath { get; } = configPath;

	public string BackupPath => ConfigPath + ".bak";

	public string TempPath => ConfigPath + ".tmp";

	public bool BackupExists()
	{
		return File.Exists(BackupPath);
	}

	public bool TempFileExists()
	{
		return File.Exists(TempPath);
	}

	public async ValueTask<ReadResult?> ReadWithRetryAsync(string path, CancellationToken cancellationToken)
	{
		for (int attempt = 1; ; ++attempt)
		{
			try
			{
				return await ReadAsync(path, cancellationToken).ConfigureAwait(false);
			}
			catch (IOException) when (attempt < ReadAttempts)
			{
				await Task.Delay(ReadRetryDelay, timeProvider, cancellationToken).ConfigureAwait(false);
			}
		}
	}

	// 没有文件时返回 null；读不到或不是 JSON 对象时抛异常
	public async ValueTask<AppConfig?> ReadLegacyAsync(string path, CancellationToken cancellationToken)
	{
		if (!File.Exists(path))
		{
			return null;
		}

		JsonObject legacy = await ReadObjectAsync(path, cancellationToken).ConfigureAwait(false) ?? throw new JsonException("The legacy config is not a JSON object.");
		return AppConfigJson.DeserializeSkippingInvalidValues(LegacyConfig.ToCurrent(legacy), path, logger);
	}

	public bool TryMoveTempFileBack()
	{
		try
		{
			File.Move(TempPath, ConfigPath);
			return true;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogSaveFailed(logger, exception, ConfigPath);
			return false;
		}
	}

	// 恢复出配置时只复制：取消或写回失败时下次照样从备份恢复，移走的话只剩备份会被当成用户删了配置
	// 没有可恢复的就移走，否则每次启动都会再当成损坏处理一遍
	// 返回 false 表示没能保留下来，已记日志
	public bool TryPreserveCorruptedFile(bool isRestored)
	{
		string target = $"{ConfigPath}.corrupt-{timeProvider.GetLocalNow().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}";

		try
		{
			if (isRestored)
			{
				File.Copy(ConfigPath, target, true);
			}
			else
			{
				File.Move(ConfigPath, target, true);
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogConfigUnreadable(logger, exception, ConfigPath);
			return false;
		}

		// 损坏的文件可能是旧版本写的，权限没收紧过，里面同样有 Cookie
		if (!OperatingSystem.IsWindows())
		{
			RestrictPermissions(target);
		}

		return true;
	}

	// 先写完临时文件再替换，写到一半中断时原文件不受影响
	public void Write(JsonObject node, bool replaceBackup)
	{
		CreateConfigDirectory();
		File.Delete(TempPath);
		WriteTempFile(node);

		if (File.Exists(ConfigPath))
		{
			File.Replace(TempPath, ConfigPath, replaceBackup ? BackupPath : null);
		}
		else
		{
			File.Move(TempPath, ConfigPath);
		}
	}

	public void RestrictPermissions()
	{
		if (OperatingSystem.IsWindows())
		{
			return;
		}

		RestrictPermissions(ConfigPath);
		RestrictPermissions(BackupPath);
	}

	// 配置、临时文件和备份都这样读：新版本可能新增了枚举名，手改也可能写错一个值，只让读不出的值回到默认值，不是能逐项清理的 JSON 对象才算损坏
	private async ValueTask<ReadResult?> ReadAsync(string path, CancellationToken cancellationToken)
	{
		if (!File.Exists(path))
		{
			return null;
		}

		try
		{
			await using FileStream stream = File.OpenRead(path);

			if (await JsonSerializer.DeserializeAsync(stream, AppConfigJsonContext.Default.AppConfig, cancellationToken).ConfigureAwait(false) is { } config)
			{
				return new ReadResult(config, false);
			}
		}
		catch (JsonException)
		{
			// 整份读不出时才逐项清理，正常的配置不多解析一遍
		}

		// 顶层的 null 反序列化不报错；不按损坏处理就会当成没有配置，下次保存还会拿它替换掉好的备份
		JsonObject root = await ReadObjectAsync(path, cancellationToken).ConfigureAwait(false) ?? throw new JsonException("The config is not a JSON object.");
		return new ReadResult(AppConfigJson.DeserializeSkippingInvalidValues(root, path, logger), true);
	}

	private static async ValueTask<JsonObject?> ReadObjectAsync(string path, CancellationToken cancellationToken)
	{
		await using FileStream stream = File.OpenRead(path);
		return await JsonNode.ParseAsync(stream, documentOptions: AppConfigJson.DocumentOptions, cancellationToken: cancellationToken).ConfigureAwait(false) as JsonObject;
	}

	private void WriteTempFile(JsonObject node)
	{
		using FileStream stream = new(TempPath, CreateTempFileOptions());
		using Utf8JsonWriter writer = new(stream, AppConfigJson.WriterOptions);
		node.WriteTo(writer);
		writer.Flush();
		stream.Flush(true);
	}

	// 配置里有登录 Cookie，Unix 上只允许当前用户读写
	private void CreateConfigDirectory()
	{
		if (Path.GetDirectoryName(ConfigPath) is not { Length: > 0 } directory)
		{
			return;
		}

		if (OperatingSystem.IsWindows())
		{
			Directory.CreateDirectory(directory);
		}
		else
		{
			Directory.CreateDirectory(directory, PrivateDirectoryMode);
		}
	}

	private static FileStreamOptions CreateTempFileOptions()
	{
		FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };

		if (!OperatingSystem.IsWindows())
		{
			options.UnixCreateMode = PrivateFileMode;
		}

		return options;
	}

	[UnsupportedOSPlatform("windows")]
	private void RestrictPermissions(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				File.SetUnixFileMode(path, PrivateFileMode);
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogPermissionsNotRestricted(logger, exception, path);
		}
	}

	[LoggerMessage(Level = LogLevel.Error, Message = "Config file {Path} cannot be read, changes will not be saved")]
	internal static partial void LogConfigUnreadable(ILogger logger, Exception exception, string path);

	[LoggerMessage(Level = LogLevel.Error, Message = "Failed to save config file {Path}")]
	internal static partial void LogSaveFailed(ILogger logger, Exception exception, string path);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Cannot restrict the permissions of {Path}")]
	private static partial void LogPermissionsNotRestricted(ILogger logger, Exception exception, string path);

	public readonly record struct ReadResult(AppConfig Config, bool HasInvalidValues);
}
