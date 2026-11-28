using System.Collections.Concurrent;

namespace BilibiliLiveRecordDownLoader.Application.Danmaku;

/// <summary>
/// 正在写的弹幕文件：写入者登记和撤销，其他线程查询；按完整路径比较，不区分大小写
/// </summary>
internal sealed class DanmakuOpenFiles
{
	private readonly ConcurrentDictionary<string, byte> _paths = new(StringComparer.OrdinalIgnoreCase);

	public bool Contains(string path)
	{
		return _paths.ContainsKey(Path.GetFullPath(path));
	}

	public bool TryAdd(string path)
	{
		return _paths.TryAdd(Path.GetFullPath(path), 0);
	}

	public void Remove(string path)
	{
		_paths.TryRemove(Path.GetFullPath(path), out _);
	}
}
