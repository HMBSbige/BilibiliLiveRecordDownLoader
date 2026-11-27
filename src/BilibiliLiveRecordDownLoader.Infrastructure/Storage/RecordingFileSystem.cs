namespace BilibiliLiveRecordDownLoader.Infrastructure.Storage;

internal sealed class RecordingFileSystem : IRecordingFileSystem
{
	public bool FileExists(string path)
	{
		return File.Exists(path);
	}

	public long? GetFileLength(string path)
	{
		FileInfo file = new(path);
		return file.Exists ? file.Length : null;
	}

	public void CreateDirectory(string path)
	{
		Directory.CreateDirectory(path);
	}

	public void DeleteFile(string path)
	{
		File.Delete(path);
	}

	public void MoveFile(string source, string destination)
	{
		File.Move(source, destination);
	}
}
