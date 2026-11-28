using System.Diagnostics.CodeAnalysis;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Configuration;

internal sealed partial class AppConfigManager(IOptions<AppConfigStorageOptions> storageOptions, TimeProvider timeProvider, ILogger<AppConfigManager> logger) : IAppConfigManager, IDisposable, IAsyncDisposable
{
	private const int SaveAttempts = 3;

	private static readonly TimeSpan SaveRetryDelay = TimeSpan.FromSeconds(1);

	private readonly AppConfigFile _file = new(storageOptions.Value.FilePath, timeProvider, logger);
	private readonly string? _legacyPath = storageOptions.Value.LegacyFilePath;
	private readonly TimeSpan _saveDelay = storageOptions.Value.SaveDelay;
	[SuppressMessage("Usage", "CA2213", Justification = "没有需要释放的等待句柄，释放后再次 Dispose 时 Wait 会抛异常")]
	private readonly SemaphoreSlim _lock = new(1, 1);
	[SuppressMessage("Usage", "CA2213", Justification = "没有定时器和链接，不需要释放，释放后再次 Dispose 时 Cancel 会抛异常")]
	private readonly CancellationTokenSource _disposal = new();
	private bool _isDirty;
	private bool _isSaveScheduled;
	private bool _isReadOnly;
	private bool _isCorruptFileInPlace;
	private bool _disposed;
	// LoadedConfig 不加锁读：volatile 保证读到新快照的线程也看得到发布之前对它的全部写入
	private volatile AppConfig? _config;

	public bool IsLegacyConfigImported { get; private set; }

	public AppConfig? LoadedConfig => _config;

	public async ValueTask<AppConfig> GetAsync(CancellationToken cancellationToken = default)
	{
		await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			return await GetOrLoadCoreAsync(cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			_lock.Release();
		}
	}

	public async ValueTask UpdateAsync(Func<AppConfig, AppConfig> update, CancellationToken cancellationToken = default)
	{
		await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			await UpdateCoreAsync(update, cancellationToken).ConfigureAwait(false);
			ScheduleSave();
		}
		finally
		{
			_lock.Release();
		}
	}

	public async ValueTask UpdateAndSaveAsync(Func<AppConfig, AppConfig> update, CancellationToken cancellationToken = default)
	{
		await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			await UpdateCoreAsync(update, cancellationToken).ConfigureAwait(false);

			// 读不到的配置不会写回，不能当作已经存下
			if (_isReadOnly)
			{
				throw new IOException($"Config file {_file.ConfigPath} cannot be read, changes will not be saved.");
			}

			try
			{
				WriteCore();
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				ScheduleSave();
				throw;
			}
		}
		finally
		{
			_lock.Release();
		}
	}

	// 退出时同步写盘：调用线程的同步上下文可能已经不再调度
	public void Dispose()
	{
		_disposal.Cancel();
		_lock.Wait();

		try
		{
			if (!_disposed)
			{
				SaveCore();
				_disposed = true;
			}
		}
		finally
		{
			_lock.Release();
		}
	}

	public ValueTask DisposeAsync()
	{
		Dispose();
		return ValueTask.CompletedTask;
	}

	private void ScheduleSave()
	{
		if (!_isSaveScheduled)
		{
			_isSaveScheduled = true;
			_ = SaveAfterDelayAsync(_disposal.Token);
		}
	}

	private async Task SaveAfterDelayAsync(CancellationToken cancellationToken)
	{
		try
		{
			for (int attempt = 1; attempt <= SaveAttempts; ++attempt)
			{
				await Task.Delay(attempt is 1 ? _saveDelay : SaveRetryDelay, timeProvider, cancellationToken).ConfigureAwait(false);
				await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);

				try
				{
					// 先清掉标记：SaveCore 抛异常时之后的修改还能重新排程
					_isSaveScheduled = false;

					if (SaveCore())
					{
						return;
					}

					// 还要重试时仍算已排程：等待期间的修改不另起一轮，下次重试会一并写入
					_isSaveScheduled = attempt < SaveAttempts;
				}
				finally
				{
					_lock.Release();
				}
			}
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
		}
		catch (Exception exception)
		{
			AppConfigFile.LogSaveFailed(logger, exception, _file.ConfigPath);
		}
	}

	private async ValueTask UpdateCoreAsync(Func<AppConfig, AppConfig> update, CancellationToken cancellationToken)
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		AppConfig current = await GetOrLoadCoreAsync(cancellationToken).ConfigureAwait(false);
		_config = update(current).Normalize();
		_isDirty = true;
	}

	private async ValueTask<AppConfig> GetOrLoadCoreAsync(CancellationToken cancellationToken)
	{
		if (_config is null)
		{
			(_config, _isDirty) = await LoadCoreAsync(cancellationToken).ConfigureAwait(false);

			if (!SaveCore())
			{
				ScheduleSave();
			}
		}

		return _config;
	}

	private async ValueTask<(AppConfig Config, bool Unsaved)> LoadCoreAsync(CancellationToken cancellationToken)
	{
		AppConfig? config = null;
		bool unsaved = false;

		try
		{
			// 丢掉了读不出的值时马上写回清理后的内容
			if (await _file.ReadWithRetryAsync(_file.ConfigPath, cancellationToken).ConfigureAwait(false) is { } read)
			{
				(config, unsaved) = read;
			}
			// 上次保存在替换文件时中断，新内容还留在临时文件里；只剩备份时视为用户删除配置来重置
			else if (_file.TempFileExists())
			{
				if (await TryRestoreTempFileAsync(cancellationToken).ConfigureAwait(false) is { } restored)
				{
					config = restored.Config;
					// 临时文件已经完整写好，先放回原处：重写要先删掉这份唯一的最新内容，写不成就只剩更旧的备份
					unsaved = !_file.TryMoveTempFileBack() || restored.HasInvalidValues;
				}
				else
				{
					config = await TryRestoreAsync(_file.BackupPath, cancellationToken).ConfigureAwait(false);
					unsaved = config is not null;
				}
			}

			// 没有备份才算第一次运行；用户删配置文件来重置时备份还在，不导入旧版
			if (config is null && !_file.BackupExists() && await TryImportLegacyAsync(cancellationToken).ConfigureAwait(false) is { } legacy)
			{
				config = legacy;
				unsaved = true;
				IsLegacyConfigImported = true;
			}
		}
		catch (JsonException exception)
		{
			LogConfigCorrupted(logger, exception, _file.ConfigPath);
			config = await TryRestoreAsync(_file.BackupPath, cancellationToken).ConfigureAwait(false);
			PreserveCorruptedFile(config is not null);
			unsaved = config is not null;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// 读不到时不能用默认值覆盖用户的配置
			AppConfigFile.LogConfigUnreadable(logger, exception, _file.ConfigPath);
			_isReadOnly = true;
		}

		AppConfig normalized = (config ?? new AppConfig()).Normalize();
		_file.RestrictPermissions();

		return (normalized, unsaved);
	}

	private async ValueTask<AppConfig?> TryImportLegacyAsync(CancellationToken cancellationToken)
	{
		if (_legacyPath is null)
		{
			return null;
		}

		foreach (string path in (string[])[_legacyPath, LegacyConfig.GetBackupPath(_legacyPath)])
		{
			if (await TryReadLegacyAsync(path, cancellationToken).ConfigureAwait(false) is { } config)
			{
				LogLegacyImported(logger, path);
				return config;
			}
		}

		return null;
	}

	// 旧版的文件只读不改，退回旧版时还能接着用
	private async ValueTask<AppConfig?> TryReadLegacyAsync(string path, CancellationToken cancellationToken)
	{
		try
		{
			return await _file.ReadLegacyAsync(path, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
		{
			LogLegacyUnreadable(logger, exception, path);
			return null;
		}
	}

	private async ValueTask<AppConfig?> TryRestoreAsync(string path, CancellationToken cancellationToken)
	{
		try
		{
			AppConfig? config = (await _file.ReadWithRetryAsync(path, cancellationToken).ConfigureAwait(false))?.Config;

			if (config is not null)
			{
				LogRestored(logger, path);
			}

			return config;
		}
		catch (JsonException exception)
		{
			LogConfigCorrupted(logger, exception, path);
			return null;
		}
		// 一直读不到也按没有备份处理，不改成只读：否则备份始终读不到时配置再也存不了
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogBackupUnreadable(logger, exception, path);
			return null;
		}
	}

	// 只有内容损坏才退回备份：暂时读不到时退回备份再写盘会删掉这份唯一的最新内容
	private async ValueTask<AppConfigFile.ReadResult?> TryRestoreTempFileAsync(CancellationToken cancellationToken)
	{
		try
		{
			AppConfigFile.ReadResult? read = await _file.ReadWithRetryAsync(_file.TempPath, cancellationToken).ConfigureAwait(false);

			if (read is not null)
			{
				LogRestored(logger, _file.TempPath);
			}

			return read;
		}
		catch (JsonException exception)
		{
			LogConfigCorrupted(logger, exception, _file.TempPath);
			return null;
		}
	}

	private void PreserveCorruptedFile(bool isRestored)
	{
		if (!_file.TryPreserveCorruptedFile(isRestored))
		{
			_isReadOnly = true;
		}
		else if (isRestored)
		{
			_isCorruptFileInPlace = true;
		}
	}

	private bool SaveCore()
	{
		try
		{
			WriteCore();
			return true;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			AppConfigFile.LogSaveFailed(logger, exception, _file.ConfigPath);
			return false;
		}
	}

	// Dispose 之后才第一次加载时，恢复或导入的内容不再写，下次启动会重新来过
	private void WriteCore()
	{
		if (_config is null || _isReadOnly || !_isDirty || _disposed)
		{
			return;
		}

		// 原处还是损坏的文件时不拿它替换备份
		_file.Write(AppConfigJson.ToPersistedNode(_config), !_isCorruptFileInPlace);
		_isDirty = false;
		_isCorruptFileInPlace = false;
	}

	[LoggerMessage(Level = LogLevel.Error, Message = "Config file {Path} is corrupted")]
	private static partial void LogConfigCorrupted(ILogger logger, Exception exception, string path);

	[LoggerMessage(Level = LogLevel.Error, Message = "Config backup {Path} cannot be read")]
	private static partial void LogBackupUnreadable(ILogger logger, Exception exception, string path);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Config restored from {Path}")]
	private static partial void LogRestored(ILogger logger, string path);

	[LoggerMessage(Level = LogLevel.Information, Message = "Imported the legacy config from {Path}")]
	private static partial void LogLegacyImported(ILogger logger, string path);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Legacy config file {Path} cannot be imported")]
	private static partial void LogLegacyUnreadable(ILogger logger, Exception exception, string path);
}
