namespace BilibiliLiveRecordDownLoader.Domain.Storage;

// 失败时抛 IOException 或 UnauthorizedAccessException，由调用方决定是否记日志、能否继续
public interface IRecordingFileSystem
{
	bool FileExists(string path);

	// 文件不存在时为 null
	long? GetFileLength(string path);

	void CreateDirectory(string path);

	void DeleteFile(string path);

	// 目标已存在时失败，不覆盖
	void MoveFile(string source, string destination);
}
