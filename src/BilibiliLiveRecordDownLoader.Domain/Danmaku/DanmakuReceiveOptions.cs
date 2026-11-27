namespace BilibiliLiveRecordDownLoader.Domain.Danmaku;

/// <summary>连接期间也能改，弹幕源在 <see cref="Changed"/> 时同步更新解析开关</summary>
public sealed class DanmakuReceiveOptions
{
	// 在设置者的线程上同步触发，设置返回时弹幕源已经换了开关
	public event Action? Changed;

	public bool IncludeChat
	{
		get => Volatile.Read(ref field);
		set
		{
			Volatile.Write(ref field, value);
			Changed?.Invoke();
		}
	}

	public bool IncludeRaw
	{
		get => Volatile.Read(ref field);
		set
		{
			Volatile.Write(ref field, value);
			Changed?.Invoke();
		}
	}
}
