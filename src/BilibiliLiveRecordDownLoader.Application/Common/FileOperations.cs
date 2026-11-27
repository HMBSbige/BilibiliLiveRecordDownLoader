namespace BilibiliLiveRecordDownLoader.Application.Common;

internal static partial class FileOperations
{
	public static StringComparison PathComparison { get; } = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

	// 失败记在调用方的 logger 下，日志归属不随文件系统的实现变化
	public static bool TryDeleteFile(this IRecordingFileSystem fileSystem, string path, ILogger logger)
	{
		try
		{
			fileSystem.DeleteFile(path);
			return true;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogDeleteFailed(logger, exception, path);
			return false;
		}
	}

	public static bool IsSamePath(string path1, string path2)
	{
		return string.Equals(Path.GetFullPath(path1), Path.GetFullPath(path2), PathComparison);
	}

	public static string GetQueueKey(string path)
	{
		return Path.GetPathRoot(Path.GetFullPath(path)) ?? string.Empty;
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to delete {Path}")]
	private static partial void LogDeleteFailed(ILogger logger, Exception exception, string path);
}
