using Microsoft.Extensions.Time.Testing;
using System.Collections.Concurrent;

namespace BilibiliLive.Tests.Fakes;

internal sealed class ManualTimeProvider : FakeTimeProvider
{
	public ConcurrentQueue<TimeSpan> Delays { get; } = new();

	public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
	{
		Delays.Enqueue(dueTime);
		// 同步触发，不排进可能被其他并行测试占满的线程池
		return base.CreateTimer(callback, state, TimeSpan.Zero, period);
	}
}
